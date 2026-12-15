using System;
using System.IO;
using DSPCore;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Fractionation.Fractionators;
using static FE.Logic.DataCenter.DataCenterInventory;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>按方向注册 FE 联机消息，收包时先核验会话和发送者。</summary>
internal static class DspCoreSync {
    internal const string Prefix = PluginInfo.PLUGIN_GUID + "/";
    internal const string CivilizationStateId = Prefix + "civilization-state";
    internal const string AdvancedTowerStateId = Prefix + "advanced-tower-state";

    internal static void Register() {
        RegisterUpdate(CivilizationStateId, ApplyCivilizationState);
        RegisterUpdate(AdvancedTowerStateId, reader => {
            bool full = reader.ReadBoolean();
            byte[] data = ReadBytes(reader);
            if (data.Length > 0) { Multiplayer.Read(data, r => AdvancedFractionatorRuntime.ApplySnapshot(r, full)); }
        });
        NebulaMultiplayerModAPI.RegisterActions();
        AnalysisTargetSync.Register();
        ChallengeNetwork.Register();
        MaterialLeases.Register();
        MemoryDeliverySync.Register();
        MetadataExchangeSync.Register();
        MonumentNetwork.Register();
        MonumentProjectiles.Register();
        StationModeSync.Register();
    }

    private static bool IsRemoteClient(MultiplayerPacketContext ctx) {
        if (!Multiplayer.IsHost || ctx.IsLocalEcho || ctx.SenderIsHost || ctx.SenderPlayerId == 0) { return false; }
        var players = Multiplayer.Session.Players;
        for (int i = 0; i < players.Count; i++) {
            if (players[i] == ctx.SenderPlayerId) { return true; }
        }
        return false;
    }

    internal static void RegisterRequest(string id, Action<BinaryReader, ushort> receive) {
        Multiplayer.RegisterHostRelay(id, PluginInfo.PLUGIN_GUID, (bytes, ctx) => {
            if (!IsRemoteClient(ctx)) { return; }
            Multiplayer.Read(bytes, reader => receive(reader, ctx.SenderPlayerId));
        });
    }

    internal static void RegisterUpdate(string id, Action<BinaryReader> receive) {
        Multiplayer.RegisterPacket(id, PluginInfo.PLUGIN_GUID, (bytes, ctx) => {
            if (Multiplayer.IsClient && ctx.SenderIsHost && !ctx.IsLocalEcho) { Multiplayer.Read(bytes, receive); }
        });
    }

    /// <summary>发起端已应用的变更由主机复核，通过后只转发给其他客户端。</summary>
    internal static void RegisterChange(string id, Func<BinaryReader, bool> apply) {
        RegisterUpdate(id, reader => apply(reader));
        Multiplayer.RegisterHostRelay(id, PluginInfo.PLUGIN_GUID, (bytes, ctx) => {
            if (!IsRemoteClient(ctx)) { return; }
            Multiplayer.Read(bytes, reader => {
                if (apply(reader)) { Multiplayer.SendPacketToOthers(ctx.SenderPlayerId, id, bytes); }
            });
        });
    }

    internal static void SendChange(string id, Action<BinaryWriter> write) {
        if (Multiplayer.IsClient) { Multiplayer.SendHostRelay(id, write); }
        else if (Multiplayer.IsHost) { Multiplayer.SendPacket(id, write); }
    }

    internal static void WriteBytes(BinaryWriter writer, byte[] data) {
        writer.Write(data.Length);
        writer.Write(data);
    }

    internal static byte[] ReadBytes(BinaryReader reader, int maximum = int.MaxValue) {
        int length = reader.ReadInt32();
        if (length < 0 || length > maximum || length > reader.BaseStream.Length - reader.BaseStream.Position) {
            throw new InvalidDataException("万物分馏联机数据长度无效。");
        }
        return reader.ReadBytes(length);
    }

    /// <summary>按块到达应用快照，未到达的块保持本端状态。</summary>
    private static void ApplyCivilizationState(BinaryReader reader) {
        byte[] data = ReadBytes(reader);
        long fragments = reader.ReadInt64();
        long fragmentInc = reader.ReadInt64();
        long memory = reader.ReadInt64();
        long memoryInc = reader.ReadInt64();
        int configuredMaxStack = reader.ReadInt32();
        bool civilizationApplied = false;
        bool dataCenterApplied = false;
        Multiplayer.Read(data, r => r.ReadBlocks(
            ("Civilization", br => {
                CivilizationModule.Import(br);
                civilizationApplied = true;
            }),
            ("DataCenter", br => {
                // 稀疏导入前清空旧库存，保留客户端活跃取料租约。
                ResetForMultiplayerSnapshot();
                Import(br);
                dataCenterApplied = true;
            }),
            ("StationModes", FE.Logic.Station.StationManager.Import),
            ("BasicTowerFlags", FractionatorOutputState.ImportNonDefaultFullStackFlags)
        ));
        if (StackingManager.ConfiguredMaxStack != configuredMaxStack) {
            StackingManager.ConfiguredMaxStack = configuredMaxStack;
            StackingManager.SyncRuntimeState();
        }
        // 分块广播时没有到达 DataCenter 块就保留本端库存；Frag 与 Memory 只在库存块到达时按绝对值覆盖。
        if (dataCenterApplied) {
            lock (centerItemCount) {
                long fragmentCount = Math.Max(0L, fragments);
                long fragmentMaxInc = fragmentCount > long.MaxValue / 10L ? long.MaxValue : fragmentCount * 10L;
                centerItemCount[IFE残片] = fragmentCount;
                centerItemInc[IFE残片] = Math.Max(0L, Math.Min(fragmentInc, fragmentMaxInc));

                long memoryCount = Math.Max(0L, memory);
                long memoryMaxInc = memoryCount > long.MaxValue / 10L ? long.MaxValue : memoryCount * 10L;
                centerItemCount[IFE记忆源点] = memoryCount;
                centerItemInc[IFE记忆源点] = Math.Max(0L, Math.Min(memoryInc, memoryMaxInc));
            }
        }
        // 文明与物品互相依赖，只有槽位设置到达时无需重算。
        if (civilizationApplied || dataCenterApplied) {
            CivilizationModule.AfterImport();
            VanillaRecipeManager.RefreshComputedTimes();
        }
    }
}
