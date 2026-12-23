using System;
using System.Collections.Generic;
using System.IO;
using DSPCore;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using FE.Logic.DataCenter;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Fractionation.Fractionators;
using static FE.Logic.DataCenter.DataCenterInventory;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>FE 联机会话、主机快照和玩家动作入口。</summary>
public static class NebulaMultiplayerModAPI {
    public const int ProtocolVersion = 27;
    private const string ActionId = DspCoreSync.Prefix + "civilization-action";
    private const string RecoveryId = DspCoreSync.Prefix + "exploration-recovery";
    private const string ItemId = DspCoreSync.Prefix + "center-item-change";
    private const string LongItemId = DspCoreSync.Prefix + "center-item-change-long";
    private const string BuildingId = DspCoreSync.Prefix + "building-change";
    private enum ActionType { ClaimExploration = 1, DiscoverExploration = 3, ClaimRelic = 4 }

    public static bool IsMultiplayerActive => Multiplayer.IsMultiplayerActive;
    public static bool IsClient => Multiplayer.IsClient;
    internal static int LocalOwner => Multiplayer.LocalPlayerId;
    public static bool IsOthers() => Multiplayer.IsHandlingRemoteRequest;

    private static bool sessionActive;
    private static IDisposable sessionChangedSub;
    private static IDisposable playerJoinedSub;
    private static IDisposable playerLeftSub;
    private static MultiplayerMessageSender actionSender;
    private static PacketSender recoverySender;
    private static MultiplayerMessageSender itemSender;
    private static MultiplayerMessageSender longItemSender;
    private static MultiplayerMessageSender buildingSender;

    public static void Compatible(ModContext mod) {
        StationModeSync.Initialize();
        DspCoreSync.Register(mod);
        sessionChangedSub?.Dispose();
        playerJoinedSub?.Dispose();
        playerLeftSub?.Dispose();
        sessionChangedSub = mod.OnSessionChanged(OnSessionChanged);
        playerJoinedSub = mod.OnPlayerJoined(OnPlayerJoined);
        playerLeftSub = mod.OnPlayerLeft(OnPlayerLeft);
        OnSessionChanged(Multiplayer.Session);
    }

    internal static void Unsubscribe() {
        sessionChangedSub?.Dispose();
        sessionChangedSub = null;
        playerJoinedSub?.Dispose();
        playerJoinedSub = null;
        playerLeftSub?.Dispose();
        playerLeftSub = null;
        OnSessionChanged(MultiplayerSessionState.Inactive);
    }

    private static void OnSessionChanged(MultiplayerSessionState state) {
        // 玩家进出也会更新会话快照，只有会话起止才初始化或清理事务。
        if (sessionActive == state.IsActive) { return; }
        sessionActive = state.IsActive;
        if (state.IsActive) {
            MemoryDeliverySync.Initialize();
            return;
        }
        MemoryDeliverySync.ResetSession();
        MonumentProjectiles.Clear();
        CivilizationRecoveryManager.ResetNetworkRequestThrottle();
    }

    private static void OnPlayerLeft(ushort playerId) {
        if (!Multiplayer.IsHost) { return; }
        MemoryDeliverySync.PlayerLeft(playerId);
        MaterialLeases.PlayerLeft(playerId);
    }

    private static void OnPlayerJoined(ushort playerId) {
        if (!Multiplayer.IsHost || playerId == 0) { return; }
        DspCoreSync.CivilizationStateSender?.SendToPlayer(playerId,
            BuildCivilizationState(true, true, true, includeBasicTowerFlags: true));
        byte[] towerState = BuildTowerState(true);
        if (towerState != null) {
            DspCoreSync.AdvancedTowerStateSender?.SendToPlayer(playerId, towerState);
        }
    }

    /// <summary>主机只广播变化的块，客户端保留其他域的状态。</summary>
    public static void BroadcastCivilizationState(bool civilizationDirty, bool dataCenterDirty, bool stationModesDirty) {
        if (!Multiplayer.IsHost || !civilizationDirty && !dataCenterDirty && !stationModesDirty) { return; }
        DspCoreSync.CivilizationStateSender?.Send(
            BuildCivilizationState(civilizationDirty, dataCenterDirty, stationModesDirty));
    }

    public static void BroadcastCivilizationState() => BroadcastCivilizationState(true, true, true);

    private static byte[] BuildCivilizationState(bool civilizationDirty, bool dataCenterDirty,
        bool stationModesDirty, bool includeBasicTowerFlags = false) {
        List<(string Tag, Action<BinaryWriter> Action)> blocks = [];
        if (civilizationDirty) { blocks.Add(("Civilization", CivilizationModule.Export)); }
        if (dataCenterDirty) { blocks.Add(("DataCenter", Export)); }
        if (stationModesDirty) { blocks.Add(("StationModes", FE.Logic.Station.StationManager.Export)); }
        if (includeBasicTowerFlags) { blocks.Add(("BasicTowerFlags", FractionatorOutputState.ExportNonDefaultFullStackFlags)); }

        long fragments, fragmentInc, memory, memoryInc;
        lock (centerItemCount) {
            fragments = centerItemCount[IFE残片];
            fragmentInc = centerItemInc[IFE残片];
            memory = centerItemCount[IFE记忆源点];
            memoryInc = centerItemInc[IFE记忆源点];
        }
        byte[] data = Multiplayer.Write(w => w.WriteBlocks(blocks.ToArray()));
        return Multiplayer.Write(w => {
            DspCoreSync.WriteBytes(w, data);
            w.Write(fragments);
            w.Write(fragmentInc);
            w.Write(memory);
            w.Write(memoryInc);
            w.Write(StackingManager.ConfiguredMaxStack);
        });
    }

    /// <summary>主机按秒广播变化的高级塔，玩家加入时补发完整状态。</summary>
    public static void BroadcastAdvancedFractionatorState(bool fullSnapshot = false) {
        if (!Multiplayer.IsHost) { return; }
        byte[] payload = BuildTowerState(fullSnapshot);
        if (payload != null) { DspCoreSync.AdvancedTowerStateSender?.Send(payload); }
    }

    private static byte[] BuildTowerState(bool fullSnapshot) {
        bool changed = fullSnapshot;
        byte[] data = Multiplayer.Write(w => {
            if (fullSnapshot) { AdvancedFractionatorRuntime.Export(w); }
            else { changed = AdvancedFractionatorRuntime.ExportChanges(w); }
        });
        if (!changed) { return null; }
        return Multiplayer.Write(w => {
            w.Write(fullSnapshot);
            DspCoreSync.WriteBytes(w, data);
        });
    }

    internal static void RegisterActions(ModContext mod) {
        actionSender = DspCoreSync.RegisterRequest(mod, ActionId, ReceiveAction);
        recoverySender = DspCoreSync.RegisterUpdate(mod, RecoveryId, ReceiveRecovery);
        itemSender = mod.RegisterStateChange(ItemId, r => {
            int item = r.ReadInt32(), count = r.ReadInt32(), inc = r.ReadInt32();
            if (Multiplayer.IsHost && count < 0) { return false; }
            CenterItemChangeApply.Apply(item, count, inc);
            return true;
        });
        longItemSender = mod.RegisterStateChange(LongItemId, r => {
            int item = r.ReadInt32();
            long count = r.ReadInt64(), inc = r.ReadInt64();
            if (Multiplayer.IsHost && count < 0) { return false; }
            CenterItemChangeApply.Apply(item, count, inc);
            return true;
        });
        buildingSender = mod.RegisterStateChange(BuildingId, ReceiveBuildingChange);
    }

    internal static void SendItemChange(int item, int count, int inc) => itemSender?.Send(w => {
        w.Write(item);
        w.Write(count);
        w.Write(inc);
    });

    internal static void SendItemChange(int item, long count, long inc) => longItemSender?.Send(w => {
        w.Write(item);
        w.Write(count);
        w.Write(inc);
    });

    internal static void SendBuildingChange(int building, int type, int planet, int entity, int item) =>
        buildingSender?.Send(w => {
            w.Write(building);
            w.Write(type);
            w.Write(planet);
            w.Write(entity);
            w.Write(item);
        });

    private static bool ReceiveBuildingChange(BinaryReader r) {
        int building = r.ReadInt32(), type = r.ReadInt32(), planet = r.ReadInt32(), entity = r.ReadInt32(), item = r.ReadInt32();
        if (!FractionatorTowerCatalog.IsActiveFractionator(building)) { return false; }
        return type switch {
            2 => AdvancedRecipeSelectionSync.ApplyPacket(planet, entity, item),
            3 => AdvancedRecipeSelectionSync.ApplyRequireFullStackPacket(planet, entity, item != 0),
            _ => false,
        };
    }

    public static bool RequestExplorationClaim(int markId) => RequestAction(ActionType.ClaimExploration, markId);
    public static void RequestExplorationDiscovery() => RequestAction(ActionType.DiscoverExploration, 0);
    internal static void RequestRelicClaim(int index) => RequestAction(ActionType.ClaimRelic, index);

    private static bool RequestAction(ActionType type, int markId) =>
        IsClient && actionSender != null && actionSender.Send(w => {
            w.Write((int)type);
            w.Write(markId);
        });

    private static void ReceiveAction(BinaryReader reader, ushort playerId) {
        var action = (ActionType)reader.ReadInt32();
        int markId = reader.ReadInt32();
        if (!Multiplayer.TryGetPlayerLocation(playerId, out int planet, out var position)) { return; }
        switch (action) {
            case ActionType.DiscoverExploration:
                ExplorationManager.DiscoverNearby(position, planet);
                break;
            case ActionType.ClaimExploration:
                ExplorationManager.TryClaimFromClient(markId, position, planet);
                break;
            case ActionType.ClaimRelic:
                RelicManager.TryClaimFromClient(markId, position, planet);
                break;
        }
    }

    /// <summary>广播已经结算的回收事实，各客户端仅用自己的语言显示，不执行奖励。</summary>
    public static void BroadcastExplorationRecovery(ExplorationMark mark) {
        if (mark == null || !Multiplayer.IsHost) { return; }
        recoverySender?.Send(w => {
            w.Write((int)mark.Kind);
            w.Write(mark.ContentId ?? string.Empty);
            w.Write(mark.ItemId);
            w.Write(mark.Count);
            w.Write(mark.BonusMemory);
            w.Write(mark.Quality);
        });
    }

    private static void ReceiveRecovery(BinaryReader reader) {
        var mark = new ExplorationMark {
            Kind = (ExplorationMarkKind)reader.ReadInt32(), ContentId = reader.ReadString(),
            ItemId = reader.ReadInt32(), Count = reader.ReadInt32(), BonusMemory = reader.ReadInt32(), Quality = reader.ReadInt32(),
        };
        if (!Enum.IsDefined(typeof(ExplorationMarkKind), mark.Kind)
            || mark.Quality is < 1 or > 3 || mark.Count < 0 || mark.BonusMemory < 0) {
            LogError("探索回收包的类型、质量或数量无效，已忽略。");
            return;
        }
        CivilizationModule.QueueRecoveryPopup(mark);
    }
}

/// <summary>
/// 应用数据中心增量：正数入账，负数走 Take 路径；防御 int/long.MinValue 回绕。
/// </summary>
internal static class CenterItemChangeApply {
    public static void Apply(int itemId, int count, int inc) {
        if (itemId == I沙土) {
            return;
        }
        if (count > 0) {
            if (FractionatorTowerCatalog.IsAdvancedTower(itemId)) {
                DataCenterUploadRouter.Upload(itemId, count, Math.Max(0, inc));
            } else {
                AddItemToModData(itemId, count, Math.Max(0, inc));
            }
            return;
        }
        if (count >= 0) {
            return;
        }
        // int.MinValue 取负会回绕；按最大可扣量处理，Take 会再按余额钳制。
        int takeCount = count == int.MinValue ? int.MaxValue : -count;
        if (takeCount > 0) {
            TakeItemFromModData(itemId, takeCount, out _);
        }
    }

    public static void Apply(int itemId, long count, long inc) {
        if (itemId == I沙土) {
            return;
        }
        if (count > 0) {
            if (FractionatorTowerCatalog.IsAdvancedTower(itemId)) {
                DataCenterUploadRouter.Upload(itemId, count, Math.Max(0L, inc));
            } else {
                AddItemToModData(itemId, count, Math.Max(0L, inc));
            }
            return;
        }
        if (count >= 0L) {
            return;
        }
        long takeCount = count == long.MinValue ? long.MaxValue : -count;
        if (takeCount > 0L) {
            TakeItemFromModData(itemId, takeCount, out _);
        }
    }
}
