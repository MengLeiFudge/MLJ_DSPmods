using System.Collections.Generic;
using DSPCore;

namespace FE.Compatibility.Nebula;

/// <summary>只查询主机上的远端玩家，排除 DSPCore 会解析为本地背包的玩家编号。</summary>
internal static class RemotePlayers {
    internal static bool TryGetActive(ushort playerId, out PlayerInventorySnapshot inventory,
        out int planet, out VectorLF3 position) {
        inventory = default;
        planet = 0;
        position = default;
        return Multiplayer.IsHost && playerId != 0 && playerId != Multiplayer.LocalPlayerId
            && Multiplayer.TryGetPlayerInventory(playerId, out inventory)
            && !inventory.IsLocal && inventory.PlayerId == playerId && inventory.IsConnected
            && Multiplayer.TryGetPlayerLocation(playerId, out planet, out position);
    }

    internal static void AppendActive(List<(int Id, VectorLF3 Position, int Planet)> result) {
        var players = Multiplayer.Session.Players;
        for (int i = 0; i < players.Count; i++) {
            MultiplayerPlayer player = players[i];
            if (player.IsLocal || !player.IsConnected) { continue; }
            if (TryGetActive(player.Id, out _, out int planet, out var position)) {
                result.Add((player.Id, position, planet));
            }
        }
    }
}
