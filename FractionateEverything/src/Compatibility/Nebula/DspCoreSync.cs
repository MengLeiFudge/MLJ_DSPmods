using System;
using System.IO;
using DSPCore;
using NebulaAPI;
using NebulaAPI.Interfaces;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Fractionation.Fractionators;
using static FE.Logic.DataCenter.DataCenterInventory;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>通过 DSPCore 发送和接收主机快照。</summary>
internal static class DspCoreSync {
    /// <summary>文明、亚空间库存与站模式快照。</summary>
    public const string CivilizationStateId = PluginInfo.PLUGIN_GUID + "/civilization-state";

    /// <summary>高级塔多缓存、营养与配方快照。</summary>
    public const string AdvancedTowerStateId = PluginInfo.PLUGIN_GUID + "/advanced-tower-state";

    /// <summary>当前是否已有 DSPCore transport 可以承载 FE 快照。</summary>
    public static bool Enabled => Multiplayer.HasTransport;

    /// <summary>注册 DSPCore 侧的 FE 快照处理器；重复调用覆盖同一稳定 ID。</summary>
    public static void Register() {
        Multiplayer.RegisterPacket(CivilizationStateId, PluginInfo.PLUGIN_GUID, ApplyCivilizationState);
        Multiplayer.RegisterPacket(AdvancedTowerStateId, PluginInfo.PLUGIN_GUID, ApplyAdvancedTowerState);
    }

    /// <summary>广播文明快照。</summary>
    public static void BroadcastCivilizationState(byte[] data, long fragments, long fragmentInc, long memory,
        long memoryInc, int configuredMaxStack) =>
        Multiplayer.SendPacket(CivilizationStateId,
            BuildCivilizationState(data, fragments, fragmentInc, memory, memoryInc, configuredMaxStack));

    /// <summary>向指定玩家补发文明快照。</summary>
    public static void SendCivilizationStateTo(ushort playerId, byte[] data, long fragments, long fragmentInc,
        long memory, long memoryInc, int configuredMaxStack) =>
        Multiplayer.SendPacketToPlayer(playerId, CivilizationStateId,
            BuildCivilizationState(data, fragments, fragmentInc, memory, memoryInc, configuredMaxStack));

    /// <summary>广播高级塔快照。</summary>
    public static void BroadcastAdvancedTowerState(byte[] data, bool fullSnapshot) =>
        Multiplayer.SendPacket(AdvancedTowerStateId, BuildAdvancedTowerState(data, fullSnapshot));

    /// <summary>向指定玩家补发高级塔全量快照。</summary>
    public static void SendAdvancedTowerStateTo(ushort playerId, byte[] data, bool fullSnapshot) =>
        Multiplayer.SendPacketToPlayer(playerId, AdvancedTowerStateId, BuildAdvancedTowerState(data, fullSnapshot));

    private static byte[] BuildCivilizationState(byte[] data, long fragments, long fragmentInc, long memory,
        long memoryInc, int configuredMaxStack) {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        WriteBytes(writer, data);
        writer.Write(fragments);
        writer.Write(fragmentInc);
        writer.Write(memory);
        writer.Write(memoryInc);
        writer.Write(configuredMaxStack);
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] BuildAdvancedTowerState(byte[] data, bool fullSnapshot) {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write(fullSnapshot);
        WriteBytes(writer, data);
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteBytes(BinaryWriter writer, byte[] data) {
        data ??= [];
        writer.Write(data.Length);
        writer.Write(data);
    }

    private static byte[] ReadBytes(BinaryReader reader) {
        int length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position) { throw new InvalidDataException(); }
        return reader.ReadBytes(length);
    }

    private static void ApplyCivilizationState(byte[] payload, MultiplayerPacketContext context) {
        if (!Multiplayer.IsClient || !context.SenderIsHost) { return; }
        using MemoryStream stream = new(payload ?? []);
        using BinaryReader reader = new(stream);
        byte[] data = ReadBytes(reader);
        long fragments = reader.ReadInt64();
        long fragmentInc = reader.ReadInt64();
        long memory = reader.ReadInt64();
        long memoryInc = reader.ReadInt64();
        int configuredMaxStack = reader.ReadInt32();
        CivilizationStateApply.Apply(data, fragments, fragmentInc, memory, memoryInc, configuredMaxStack);
    }

    private static void ApplyAdvancedTowerState(byte[] payload, MultiplayerPacketContext context) {
        if (!Multiplayer.IsClient || !context.SenderIsHost) { return; }
        using MemoryStream stream = new(payload ?? []);
        using BinaryReader reader = new(stream);
        bool fullSnapshot = reader.ReadBoolean();
        byte[] data = ReadBytes(reader);
        if (data.Length == 0) { return; }
        using IReaderProvider provider = NebulaModAPI.GetBinaryReader(data);
        AdvancedFractionatorRuntime.ApplySnapshot(provider.BinaryReader, fullSnapshot);
    }
}

/// <summary>
/// 应用主机文明快照，供 Nebula 原生 processor 与 DSPCore 桥共用。
/// </summary>
internal static class CivilizationStateApply {
    /// <summary>按块到达应用快照；未到达的块保持本端状态。</summary>
    public static void Apply(byte[] data, long fragments, long fragmentInc, long memory, long memoryInc,
        int configuredMaxStack) {
        if (data == null) { return; }

        bool civilizationApplied = false;
        bool dataCenterApplied = false;
        // 内层数据由 Nebula 的 LZ4 写入器生成，两条传输路径共用同一解码器。
        using (IReaderProvider provider = NebulaModAPI.GetBinaryReader(data)) {
            provider.BinaryReader.ReadBlocks(
                ("Civilization", br => {
                    CivilizationModule.Import(br);
                    civilizationApplied = true;
                }),
                ("DataCenter", br => {
                    // 稀疏 Import 不会清除缺席槽；先清空旧库存再导入主机全量快照，但不清除客户端活跃取料租约。
                    ResetForMultiplayerSnapshot();
                    Import(br);
                    dataCenterApplied = true;
                }),
                ("StationModes", FE.Logic.Station.StationManager.Import),
                ("BasicTowerFlags", FractionatorOutputState.ImportNonDefaultFullStackFlags)
            );
        }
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
        // 文明与物品互相依赖：只到达库存块时也要刷新成长效果和高级塔库存里程碑；仅槽位设置到达时无需重算。
        if (civilizationApplied || dataCenterApplied) {
            CivilizationModule.AfterImport();
            VanillaRecipeManager.RefreshComputedTimes();
        }
    }
}
