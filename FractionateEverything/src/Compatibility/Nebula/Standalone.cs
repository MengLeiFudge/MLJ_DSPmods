#if FE_STANDALONE
using FE.Logic.Civilization;

namespace FE.Compatibility.Nebula;

// 单机版不加载 Nebula 类型，所有玩家操作在本地结算。
internal static class NebulaMultiplayerModAPI {
    public const string GUID = "dsp.nebula-multiplayer-api";
    public static bool IsClient => false;
    public static bool IsMultiplayerActive => false;
    internal static int LocalOwner => 0;
    public static bool IsOthers() => false;
    public static void Compatible() { }
    internal static void Unsubscribe() { }
    internal static void Send<T>(T packet) { }
    public static void BroadcastCivilizationState(bool civilizationDirty = true, bool dataCenterDirty = true, bool stationModesDirty = true) { }
    public static void BroadcastAdvancedFractionatorState(bool fullSnapshot = false) { }
    public static bool RequestExplorationClaim(int markId) => false;
    public static void RequestExplorationDiscovery() { }
    public static void BroadcastExplorationRecovery(ExplorationMark mark) { }
}

internal static class MemoryDeliverySync {
    public static void ClearSessionState() { }
    public static bool PumpPending() => false;
    public static bool Request(int markId, int count) => false;
}

internal static class MonumentProjectiles {
    internal static void Send(int star, in SailBullet bullet) { }
    internal static void Send(int star, in DysonRocket rocket) { }
    internal static void SendCell(int star, int layer, int shell, int index, int count) { }
    internal static void Flush() { }
    internal static void Clear() { }
}
#endif
