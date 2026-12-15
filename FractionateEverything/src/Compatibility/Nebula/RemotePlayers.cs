using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>DSPCore 提供发送者身份，位置与交付库存从主机持有的 Nebula 玩家记录读取。</summary>
internal static class RemotePlayers {
    internal readonly struct State(object connection, object mecha, VectorLF3 position, int planet) {
        internal readonly object Connection = connection;
        internal readonly object Mecha = mecha;
        internal readonly VectorLF3 Position = position;
        internal readonly int Planet = planet;
    }

    private static IDictionary connected;
    private static PropertyInfo data, id, position, planet, mecha, alive;
    private static FieldInfo x, y, z;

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
            planet = data?.PropertyType.GetProperty("LocalPlanetId");
            mecha = data?.PropertyType.GetProperty("Mecha");
            position = data?.PropertyType.GetProperty("UPosition");
            x = position?.PropertyType.GetField("x");
            y = position?.PropertyType.GetField("y");
            z = position?.PropertyType.GetField("z");
            if (alive != null && id != null && planet != null && mecha != null && x != null && y != null && z != null) {
                connected = roster.GetValue(players) as IDictionary;
            }
        }
        if (connected == null) { LogWarning("未找到主机的玩家记录，无法核验远端探索和库存交付。请检查 Nebula 版本。"); }
    }

    internal static void Clear() => connected = null;

    private static VectorLF3 Position(object player) {
        object value = position.GetValue(player);
        return new VectorLF3((double)x.GetValue(value), (double)y.GetValue(value), (double)z.GetValue(value));
    }

    internal static bool TryGet(ushort playerId, out State state) {
        state = default;
        if (connected == null) { return false; }
        foreach (DictionaryEntry pair in connected) {
            object player = data.GetValue(pair.Value);
            if (player == null || (ushort)id.GetValue(player) != playerId) { continue; }
            state = new State(pair.Key, mecha.GetValue(player), Position(player), (int)planet.GetValue(player));
            return true;
        }
        return false;
    }

    internal static void AppendActive(List<(int Id, VectorLF3 Position, int Planet)> result) {
        if (connected == null) { return; }
        foreach (DictionaryEntry pair in connected) {
            object player = data.GetValue(pair.Value);
            if (player != null && (bool)alive.GetValue(pair.Key)) {
                result.Add(((ushort)id.GetValue(player), Position(player), (int)planet.GetValue(player)));
            }
        }
    }
}
