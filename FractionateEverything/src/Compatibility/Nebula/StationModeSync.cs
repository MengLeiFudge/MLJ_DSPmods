using System.Threading;
using FE.Logic.Station;
using HarmonyLib;
using NebulaAPI;
using NebulaAPI.Networking;
using NebulaAPI.Packets;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>站点上传下载设置由主机合并单方向修改，并通过文明快照中的槽位块同步。</summary>
public static class StationModeSync {
    private static int dirty;

    internal static bool TakeDirty() => Interlocked.Exchange(ref dirty, 0) != 0;

    internal static void Initialize() {
        var harmony = new Harmony(PluginInfo.PLUGIN_GUID + ".StationModeSync");
        var postfix = new HarmonyMethod(typeof(StationModeSync), nameof(MarkDirty));
        harmony.Patch(AccessTools.Method(typeof(StationManager), nameof(StationManager.SetSlotModes)), postfix: postfix);
        harmony.Patch(AccessTools.Method(typeof(StationManager), nameof(StationManager.RemoveSlotModes)), postfix: postfix);
    }

    // 蓝图粘贴和拆除也会改变槽位状态，沿现有站点入口收集变更。
    private static void MarkDirty() {
        if (NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsClient) {
            Volatile.Write(ref dirty, 1);
        }
    }

    /// <summary>提交当前窗口的单方向选项，不携带或修改库存。</summary>
    public static void Request(PlanetFactory factory, StationComponent station, int slot, bool upload, int value) {
        if (factory == null || station == null) { return; }
        var packet = new StationModePacket {
            World = ChallengeNetwork.WorldId, Planet = factory.planetId, Entity = station.entityId,
            Slot = slot, Upload = upload, Value = value,
        };
        if (NebulaMultiplayerModAPI.IsClient) { NebulaMultiplayerModAPI.Send(packet); }
        else { Execute(packet); }
    }

    /// <summary>核对真实交互站与槽位后应用命令，保留另一方向的最新设置。</summary>
    internal static void Execute(StationModePacket packet) {
        PlanetFactory factory = GameMain.galaxy?.PlanetById(packet.Planet)?.factory;
        if (factory == null || packet.Entity <= 0 || packet.Entity >= factory.entityCursor
            || factory.entityPool[packet.Entity].id != packet.Entity || packet.Value < 0
            || packet.Value > (packet.Upload ? 2 : 1)) { return; }
        ref EntityData entity = ref factory.entityPool[packet.Entity];
        if (entity.protoId is not IFE行星内物流交互站 and not IFE星际物流交互站
            || entity.stationId <= 0 || entity.stationId >= factory.transport.stationCursor) { return; }
        StationComponent station = factory.transport.stationPool[entity.stationId];
        if (station?.entityId != packet.Entity || packet.Slot < 0 || packet.Slot >= station.storage.Length) { return; }
        StationManager.ApplySlotDirection(packet.Planet, packet.Entity, packet.Slot, packet.Upload, packet.Value);
        if (!TakeDirty()) { return; }
        // 立即下发完整槽位块，也覆盖本秒尚未广播的站点变更。
        NebulaMultiplayerModAPI.BroadcastCivilizationState(civilizationDirty: false, dataCenterDirty: false,
            stationModesDirty: true);
    }
}

/// <summary>单个槽位的方向设置请求；上传值0/1/2为关/有限/无限，下载值0/1为关/开。</summary>
public sealed class StationModePacket {
    public string World { get; set; }
    public int Planet { get; set; }
    public int Entity { get; set; }
    public int Slot { get; set; }
    public bool Upload { get; set; }
    public int Value { get; set; }
}

/// <summary>仅主机接收已连接玩家的设置请求，客户端只应用主机快照。</summary>
#if !FE_STANDALONE
[RegisterPacketProcessor]
public sealed class StationModeProcessor : BasePacketProcessor<StationModePacket> {
    /// <inheritdoc />
    public override void ProcessPacket(StationModePacket packet, INebulaConnection connection) {
        if (IsHost && packet != null && packet.World == ChallengeNetwork.WorldId
            && NebulaMultiplayerModAPI.GetPlayer(connection) != null) { StationModeSync.Execute(packet); }
    }
}
#endif
