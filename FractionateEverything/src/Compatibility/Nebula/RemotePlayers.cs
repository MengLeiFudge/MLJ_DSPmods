using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DSPCore;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>位置由 DSPCore 提供。仅连接存活、交付回执和机甲背包仍需访问 Nebula 记录。</summary>
internal static class RemotePlayers {
    internal readonly struct State(object connection, object mecha, VectorLF3 position, int planet) {
        internal readonly object Connection = connection;
        internal readonly object Mecha = mecha;
        internal readonly VectorLF3 Position = position;
        internal readonly int Planet = planet;
    }

    private static IDictionary connected;
    private static PropertyInfo data, id, mecha, alive;

    // 仅在主机建房时绑定可选类型。会话内字典由 Nebula 原位维护，包括断线重连。
    internal static void Initialize() {
        var multiplayer = AccessTools.TypeByName("NebulaWorld.Multiplayer");
        object session = multiplayer?.GetProperty("Session")?.GetValue(null);
        object server = session?.GetType().GetProperty("Server")?.GetValue(session);
        object players = server?.GetType().GetProperty("Players")?.GetValue(server);
        var roster = players?.GetType().GetProperty("Connected");
        var types = roster?.PropertyType.GetGenericArguments();
        if (types is { Length: 2 }) {
            alive = types[0].GetProperty("IsAlive");
            data = types[1].GetProperty("Data");
            id = data?.PropertyType.GetProperty("PlayerId");
            mecha = data?.PropertyType.GetProperty("Mecha");
            if (alive != null && id != null && mecha != null) {
                connected = roster.GetValue(players) as IDictionary;
            }
        }
        if (connected == null) { LogWarning("未找到主机的玩家记录，无法核验连接存活状态和库存交付。请检查 Nebula 版本。"); }
    }

    internal static void Clear() => connected = null;

    internal static bool TryGetDeliveryState(ushort playerId, out State state) {
        state = default;
        if (connected == null || !Multiplayer.TryGetPlayerLocation(playerId, out int planet, out var position)) { return false; }
        foreach (DictionaryEntry pair in connected) {
            object player = data.GetValue(pair.Value);
            if (player == null || (ushort)id.GetValue(player) != playerId) { continue; }
            state = new State(pair.Key, mecha.GetValue(player), position, planet);
            return true;
        }
        return false;
    }

    internal static void AppendActive(List<(int Id, VectorLF3 Position, int Planet)> result) {
        if (connected == null) { return; }
        foreach (DictionaryEntry pair in connected) {
            object player = data.GetValue(pair.Value);
            if (player == null || !(bool)alive.GetValue(pair.Key)) { continue; }
            if (Multiplayer.TryGetPlayerState((ushort)id.GetValue(player), out var state)) {
                result.Add((state.PlayerId, new VectorLF3(state.UPositionX, state.UPositionY, state.UPositionZ), state.PlanetId));
            }
        }
    }
}
