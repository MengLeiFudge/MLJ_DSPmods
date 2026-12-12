using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using FE.Configuration;
using FE.Logic.Civilization;
using FE.Logic.DataCenter;
using HarmonyLib;
using NebulaAPI;
using NebulaAPI.DataStructures;
using NebulaAPI.GameState;
using NebulaAPI.Networking;
using NebulaAPI.Packets;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>统一库存交付事务；主机保存两个实体背包与实际接收结果，等待客户端确认后恢复普通库存同步。</summary>
public static class MemoryDeliverySync {
    private static readonly Dictionary<INebulaConnection, (string RequestId, IPlayerData Player)> AwaitingConfirmation = [];
    private static MemoryDeliveryPacket pending;
    private static string lastConfirmed;
    private static long lastSendTick;
    private static bool guardInstalled;
    private static FieldInfo mechaDataField;
    private static PropertyInfo mechaDataProperty;
    private static bool unavailableShown;

    /// <summary>交付等待期间暂缓把取料额度转换成物品，避免旧背包快照遗漏新领取物料。</summary>
    internal static bool ClientBusy => pending != null;

    /// <summary>同星图不同创建时间仍是不同世界，切档不能重放旧交付；复用同一个世界身份缓存。</summary>
    private static string WorldId => ChallengeNetwork.WorldId;

    /// <summary>只拦截事务等待期间的远端背包整包覆盖，不改动Nebula的磁盘格式。</summary>
    public static void Initialize() {
        MaterialLeases.Initialize();
        if (guardInstalled) { return; }
        Type type = AccessTools.TypeByName("NebulaNetwork.PacketProcessors.Players.PlayerMechaDataProcessor");
        MethodInfo method = type == null ? null : AccessTools.DeclaredMethod(type, "ProcessPacket");
        Type packetType = method?.GetParameters().FirstOrDefault()?.ParameterType;
        mechaDataField = packetType == null ? null : AccessTools.Field(packetType, "Data");
        mechaDataProperty = packetType == null ? null : AccessTools.Property(packetType, "Data");
        if (method == null || mechaDataField == null && mechaDataProperty == null) {
            LogWarning("未找到Nebula背包同步入口，客户端自动交付暂不可用。");
            return;
        }
        new Harmony(PluginInfo.PLUGIN_GUID + ".MemoryDelivery").Patch(method,
            prefix: new HarmonyMethod(typeof(MemoryDeliverySync), nameof(PreservePendingInventory)));
        guardInstalled = true;
    }

    /// <summary>事务等待期间保留已经结算的库存，能量和其他机甲字段仍按Nebula原有流程更新。</summary>
    private static void PreservePendingInventory(object packet, object conn) {
        if (conn is not INebulaConnection connection || !AwaitingConfirmation.TryGetValue(connection, out var waiting)) { return; }
        if ((mechaDataField?.GetValue(packet) ?? mechaDataProperty?.GetValue(packet)) is IMechaData incoming) {
            incoming.Inventory = waiting.Player.Mecha.Inventory;
            incoming.DeliveryPackage = waiting.Player.Mecha.DeliveryPackage;
        }
    }

    /// <summary>文明切档时丢弃旧世界的交付流水；背包保护补丁与取料租约由其他入口管理。</summary>
    public static void ClearSessionState() {
        AwaitingConfirmation.Clear();
        pending = null; lastConfirmed = null; lastSendTick = 0;
    }

    /// <summary>会话结束后远端背包由Nebula持久状态恢复，不对未知结算结果盲目退款。</summary>
    public static void ResetSession() {
        ClearSessionState();
        MaterialLeases.EndSession();
        unavailableShown = false;
    }

    /// <summary>等待回执时沿用相同请求重发，不能重新扣背包。</summary>
    public static bool PumpPending() {
        MaterialLeases.Pump();
        if (!NebulaMultiplayerModAPI.IsClient) {
            // 每帧快筛：没有等待回执的连接就不分配临时集合。
            if (AwaitingConfirmation.Count != 0) {
                List<INebulaConnection> dead = null;
                foreach (INebulaConnection connection in AwaitingConfirmation.Keys) {
                    if (!connection.IsAlive) { (dead ??= []).Add(connection); }
                }
                if (dead != null) {
                    foreach (INebulaConnection connection in dead) { AwaitingConfirmation.Remove(connection); }
                }
            }
            return false;
        }
        if (pending == null) { return false; }
        if (pending.World != WorldId) { pending = null; return false; }
        if (GameMain.gameTick - lastSendTick >= 300) { SendPending(); }
        return true;
    }

    /// <summary>按统一顺序暂存源点；实体背包快照与亚空间已核销数量共同供主机重放结算。</summary>
    public static bool Request(int markId, int count) {
        if (!NebulaMultiplayerModAPI.IsClient || pending != null || count <= 0 || count > 2400) { return false; }
        if (!guardInstalled) {
            if (!unavailableShown) {
                unavailableShown = true;
                CivilizationModule.QueueNotification("FE.Exploration.DeliveryUnavailable".Translate());
            }
            return false;
        }
        Player player = GameMain.mainPlayer;
        StorageComponent package = player?.package;
        if (package == null || player.deliveryPackage == null) { return false; }
        byte[] before = ExportInventory(package.Export);
        byte[] deliveryBefore = ExportInventory(player.deliveryPackage.Export);
        if (ReadInventory(before) == null || ReadDelivery(deliveryBefore) == null) {
            if (!unavailableShown) {
                unavailableShown = true;
                LogWarning("玩家库存格式不符合交付协议，未扣除源点。");
                CivilizationModule.QueueNotification("FE.Exploration.DeliveryUnavailable".Translate());
            }
            return false;
        }
        long subspaceBefore = MaterialLeases.Count(IFE记忆源点, out long subspaceIncBefore);
        package.TakeItemInternal(IFE记忆源点, count, out int taken, out int inc);
        if (taken <= 0) { return false; }
        long subspaceAfter = MaterialLeases.Count(IFE记忆源点, out long subspaceIncAfter);
        pending = new MemoryDeliveryPacket {
            World = WorldId, RequestId = Guid.NewGuid().ToString("N"), MarkId = markId,
            Count = taken, Inc = inc, InventoryBefore = before, DeliveryBefore = deliveryBefore,
            TakePriority = (int[])ModSettings.TakeItemPriority.Clone(),
            SubspaceCount = (int)(subspaceBefore - subspaceAfter),
            SubspaceInc = (int)(subspaceIncBefore - subspaceIncAfter),
        };
        SendPending();
        return true;
    }

    private static void SendPending() {
        lastSendTick = GameMain.gameTick;
        NebulaModAPI.MultiplayerSession.Network.SendPacket(pending);
    }

    /// <summary>主机从连接取得身份和位置；只有原始流水可以复用既有回执。</summary>
    internal static void ReceiveRequest(MemoryDeliveryPacket packet, INebulaConnection connection) {
        if (packet.World != WorldId || !Guid.TryParseExact(packet.RequestId, "N", out _)) { return; }
        if (packet.Confirm) {
            if (AwaitingConfirmation.TryGetValue(connection, out var waiting) && waiting.RequestId == packet.RequestId) {
                AwaitingConfirmation.Remove(connection);
            }
            return;
        }
        if (!guardInstalled || packet.MarkId <= 0 || packet.Count is <= 0 or > 2400
            || packet.Inc < 0 || packet.Inc > packet.Count * 10 || packet.InventoryBefore == null
            || packet.InventoryBefore.Length > 200040 || packet.DeliveryBefore == null
            || packet.DeliveryBefore.Length > 2822 || packet.TakePriority == null || packet.TakePriority.Length != 3
            || packet.TakePriority.Distinct().Count() != 3 || packet.TakePriority.Any(source => source is < 0 or > 2)
            || packet.SubspaceCount < 0 || packet.SubspaceCount > packet.Count
            || packet.SubspaceInc < 0 || packet.SubspaceInc > packet.SubspaceCount * 10) { return; }
        IPlayerData player = NebulaMultiplayerModAPI.GetPlayer(connection);
        if (player?.Mecha == null || !NebulaMultiplayerModAPI.TryGetAuthoritativePlayerState(connection,
                out VectorLF3 position, out int planetId)) { return; }
        string fingerprint = Fingerprint(packet);
        if (ExplorationManager.TryGetMemoryReceipt(packet.RequestId, out MemoryDeliveryReceipt previous)) {
            if (previous.Owner == player.PlayerId && previous.MarkId == packet.MarkId && previous.Fingerprint == fingerprint) {
                SendReceipt(connection, packet, previous);
            }
            return;
        }
        if (AwaitingConfirmation.ContainsKey(connection)) { return; }
        // 保留原始槽数组，复核申报时只修改副本；部分接收可在原始槽上沿相同规则重放。
        StorageComponent snapshotInventory = ReadInventory(packet.InventoryBefore);
        DeliveryPackage snapshotDelivery = ReadDelivery(packet.DeliveryBefore);
        if (snapshotInventory == null || snapshotDelivery == null) { return; }
        StorageComponent.GRID[] originalInventory = snapshotInventory.grids;
        DeliveryPackage.GRID[] originalDelivery = snapshotDelivery.grids;
        int originalLastFullItem = snapshotInventory.lastFullItem;
        snapshotInventory.grids = (StorageComponent.GRID[])originalInventory.Clone();
        snapshotDelivery.grids = (DeliveryPackage.GRID[])originalDelivery.Clone();
        (int Count, int Inc, int Subspace, int SubspaceInc) offered =
            TakeOfferedItems(packet, snapshotInventory, snapshotDelivery, packet.Count);
        if (offered.Count != packet.Count || offered.Inc != packet.Inc
            || offered.Subspace != packet.SubspaceCount || offered.SubspaceInc != packet.SubspaceInc) { return; }
        (int Count, int Inc, int Subspace, int SubspaceInc) taken = default;
        bool withdrawalAttempted = false;
        MemoryDeliveryReceipt receipt = ExplorationManager.DeliverMemory(packet.RequestId, player.PlayerId, fingerprint,
            packet.MarkId, position, planetId, packet.Count, packet.Inc, requested => {
                withdrawalAttempted = true;
                if (requested == packet.Count) {
                    taken = offered;
                } else {
                    RestoreOriginalGrids();
                    taken = TakeOfferedItems(packet, snapshotInventory, snapshotDelivery, requested);
                }
                return (taken.Count, taken.Inc);
            }, result => {
                result.ReturnedSubspace = packet.SubspaceCount - taken.Subspace;
                result.ReturnedSubspaceInc = packet.SubspaceInc - taken.SubspaceInc;
                MaterialLeases.ReturnConsumed(IFE记忆源点, result.ReturnedSubspace, result.ReturnedSubspaceInc);
                if (!withdrawalAttempted) { RestoreOriginalGrids(); }
                player.Mecha.Inventory = snapshotInventory;
                player.Mecha.DeliveryPackage = snapshotDelivery;
            });
        if (receipt == null) { return; }
        AwaitingConfirmation[connection] = (packet.RequestId, player);
        SendReceipt(connection, packet, receipt);

        void RestoreOriginalGrids() {
            snapshotInventory.grids = originalInventory;
            snapshotInventory.lastFullItem = originalLastFullItem;
            snapshotDelivery.grids = originalDelivery;
        }
    }

    private static byte[] ExportInventory(Action<BinaryWriter> export) {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) { export(writer); }
        return stream.ToArray();
    }

    /// <summary>重放统一扣物规则；亚空间部分已由额度协议核销，不能在主机再次扣除自由库存。</summary>
    private static (int Count, int Inc, int Subspace, int SubspaceInc) TakeOfferedItems(
        MemoryDeliveryPacket packet, StorageComponent inventory, DeliveryPackage delivery, int requested) {
        int subspace = packet.SubspaceCount, points = packet.SubspaceInc;
        PlayerInventoryAccess.TakeItemFromInventories(inventory, delivery, packet.TakePriority,
            IFE记忆源点, requested, out int count, out int inc, wanted => {
                int taken = Math.Min(wanted, subspace);
                int takenInc = taken > 0 ? split_inc(ref subspace, ref points, taken) : 0;
                return (taken, takenInc);
            });
        return (count, inc, packet.SubspaceCount - subspace, packet.SubspaceInc - points);
    }

    /// <summary>物流背包只接受原版固定100格布局，先校验长度和物品边界再导入。</summary>
    private static DeliveryPackage ReadDelivery(byte[] bytes) {
        if (bytes == null || bytes.Length is < 422 or > 2822) { return null; }
        using var stream = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(stream);
        try {
            if (reader.ReadInt32() != 0 || reader.ReadInt32() != 100) { return null; }
            reader.ReadInt32();
            for (int i = 0; i < 100; i++) {
                int item = reader.ReadInt32();
                if (item < 0 || item >= StorageComponent.itemStackCount.Length
                    || item > 0 && LDB.items.Select(item) == null) { return null; }
                if (item == 0) { continue; }
                int count = reader.ReadInt32(), inc = reader.ReadInt32();
                if (count < 0 || inc < 0 || inc > (long)count * 10) { return null; }
                for (int field = 0; field < 4; field++) { reader.ReadInt32(); }
            }
            reader.ReadBoolean(); reader.ReadBoolean();
            int rows = reader.ReadInt32(), columns = reader.ReadInt32();
            if (rows is < 0 or > 20 || columns is < 0 or > 5 || stream.Position != stream.Length) { return null; }
            stream.Position = 0;
            var delivery = new DeliveryPackage();
            delivery.Import(reader);
            return delivery;
        } catch (EndOfStreamException) { return null; }
    }

    /// <summary>先校验原版格式的固定长度与数组上限，再调用其导入器，避免不可信长度分配。</summary>
    private static StorageComponent ReadInventory(byte[] bytes) {
        if (bytes.Length < 40 || BitConverter.ToInt32(bytes, 0) != 2) { return null; }
        int size = BitConverter.ToInt32(bytes, 32);
        int bans = BitConverter.ToInt32(bytes, 36);
        if (size is < 1 or > 10000 || bans < 0 || bans > size || bytes.Length != 40 + size * 20) { return null; }
        for (int index = 0; index < size; index++) {
            int offset = 40 + index * 20;
            int item = BitConverter.ToInt32(bytes, offset);
            int count = BitConverter.ToInt32(bytes, offset + 8);
            int inc = BitConverter.ToInt32(bytes, offset + 16);
            if (count < 0 || inc < 0 || item < 0 || item == 0 && (count != 0 || inc != 0)
                || item > 0 && LDB.items.Select(item) == null) { return null; }
        }
        var result = new StorageComponent(1);
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        result.Import(reader);
        return result;
    }

    private static string Fingerprint(MemoryDeliveryPacket packet) {
        using var hash = SHA256.Create();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) {
            writer.Write(packet.MarkId); writer.Write(packet.Count); writer.Write(packet.Inc); writer.Write(packet.InventoryBefore);
            writer.Write(packet.DeliveryBefore);
            foreach (int source in packet.TakePriority) { writer.Write(source); }
            writer.Write(packet.SubspaceCount); writer.Write(packet.SubspaceInc);
        }
        return BitConverter.ToString(hash.ComputeHash(stream.ToArray())).Replace("-", "");
    }

    private static void SendReceipt(INebulaConnection connection, MemoryDeliveryPacket packet, MemoryDeliveryReceipt receipt) {
        connection.SendPacket(new MemoryDeliveryResultPacket {
            World = packet.World, RequestId = packet.RequestId, MarkId = receipt.MarkId,
            Accepted = receipt.Accepted, AcceptedInc = receipt.AcceptedInc, Remaining = receipt.Remaining,
            ReturnedSubspace = receipt.ReturnedSubspace, ReturnedSubspaceInc = receipt.ReturnedSubspaceInc,
        });
    }

    /// <summary>客户端只退回未接收部分，重复回执不重复退款；之后允许主机恢复常规库存同步。</summary>
    internal static void ReceiveReceipt(MemoryDeliveryResultPacket packet) {
        if (packet.World != WorldId || !Guid.TryParseExact(packet.RequestId, "N", out _)) { return; }
        if (pending == null) {
            if (lastConfirmed == packet.RequestId) { SendConfirmation(packet.RequestId); }
            return;
        }
        if (packet.RequestId != pending.RequestId || packet.MarkId != pending.MarkId
            || packet.Accepted < 0 || packet.Accepted > pending.Count || packet.AcceptedInc < 0
            || packet.AcceptedInc > pending.Inc || packet.Remaining is < 0 or > 2400
            || packet.ReturnedSubspace < 0 || packet.ReturnedSubspace > pending.SubspaceCount
            || packet.ReturnedSubspaceInc < 0 || packet.ReturnedSubspaceInc > pending.SubspaceInc
            || packet.ReturnedSubspaceInc > packet.ReturnedSubspace * 10) { return; }
        int refund = pending.Count - packet.Accepted - packet.ReturnedSubspace;
        int refundInc = pending.Inc - packet.AcceptedInc - packet.ReturnedSubspaceInc;
        if (refund < 0 || refundInc < 0 || refundInc > refund * 10) { return; }
        if (refund > 0) { PlayerInventoryAccess.AddItemToPackage(IFE记忆源点, refund, refundInc); }
        lastConfirmed = pending.RequestId;
        pending = null;
        ExplorationManager.NotifyDeliveryRemaining(packet.MarkId, packet.Remaining);
        SendConfirmation(packet.RequestId);
    }

    private static void SendConfirmation(string requestId) => NebulaModAPI.MultiplayerSession.Network.SendPacket(
        new MemoryDeliveryPacket { World = WorldId, RequestId = requestId, Confirm = true });
}

/// <summary>客户端统一库存暂存请求或回执确认；重发使用同一流水、实体库存快照及取物顺序。</summary>
public sealed class MemoryDeliveryPacket {
    public string World { get; set; }
    public string RequestId { get; set; }
    public bool Confirm { get; set; }
    public int MarkId { get; set; }
    public int Count { get; set; }
    public int Inc { get; set; }
    public byte[] InventoryBefore { get; set; }
    public byte[] DeliveryBefore { get; set; }
    public int[] TakePriority { get; set; }
    public int SubspaceCount { get; set; }
    public int SubspaceInc { get; set; }
}

/// <summary>主机已提交的交付结果，不允许客户端据此再次推进任务。</summary>
public sealed class MemoryDeliveryResultPacket {
    public string World { get; set; }
    public string RequestId { get; set; }
    public int MarkId { get; set; }
    public int Accepted { get; set; }
    public int AcceptedInc { get; set; }
    public int Remaining { get; set; }
    public int ReturnedSubspace { get; set; }
    public int ReturnedSubspaceInc { get; set; }
}

[RegisterPacketProcessor]
public sealed class MemoryDeliveryProcessor : BasePacketProcessor<MemoryDeliveryPacket> {
    public override void ProcessPacket(MemoryDeliveryPacket packet, INebulaConnection conn) {
        if (IsHost && packet != null) { MemoryDeliverySync.ReceiveRequest(packet, conn); }
    }
}

[RegisterPacketProcessor]
public sealed class MemoryDeliveryResultProcessor : BasePacketProcessor<MemoryDeliveryResultPacket> {
    public override void ProcessPacket(MemoryDeliveryResultPacket packet, INebulaConnection conn) {
        if (!IsHost && packet != null) { MemoryDeliverySync.ReceiveReceipt(packet); }
    }
}
