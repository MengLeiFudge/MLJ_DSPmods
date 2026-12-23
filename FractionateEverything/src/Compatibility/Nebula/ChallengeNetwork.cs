using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using DSPCore;
using FE.Logic.Civilization;

namespace FE.Compatibility.Nebula;

/// <summary>挑战只使用主机持有的连接玩家位置；客户端不能通过动作包自报路线节点或完成量。</summary>
public static class ChallengeNetwork {
    private sealed class WorldIdentity(GameDesc game) {
        public readonly GameDesc Game = game;
        public readonly string Id = game.seedKey64.ToString(CultureInfo.InvariantCulture) + ":"
            + game.creationTime.Ticks.ToString(CultureInfo.InvariantCulture);
    }

    private static WorldIdentity worldIdentity;

    /// <summary>同一星图与创建时间构成联机世界身份，按当前描述对象复用字符串。</summary>
    internal static string WorldId {
        get {
            GameDesc game = GameMain.data?.gameDesc;
            if (game == null) { return string.Empty; }
            WorldIdentity identity = Volatile.Read(ref worldIdentity);
            if (!ReferenceEquals(identity?.Game, game)) {
                identity = new WorldIdentity(game);
                Volatile.Write(ref worldIdentity, identity);
            }
            return identity.Id;
        }
    }

    internal static List<(int Id, VectorLF3 Position, int Planet)> GetPlayers() {
        var result = new List<(int, VectorLF3, int)>();
        Player main = GameMain.mainPlayer;
        if (main != null && main.isAlive) {
            result.Add((NebulaMultiplayerModAPI.LocalOwner,
                main.uPosition, main.planetId));
        }
        RemotePlayers.AppendActive(result);
        return result;
    }

    private const string RouteId = DspCoreSync.Prefix + "challenge-route";
    private static MultiplayerMessageSender routeSender;

    internal static void Register(ModContext mod) => routeSender = DspCoreSync.RegisterRequest(mod, RouteId, (reader, sender) => {
        int markId = reader.ReadInt32();
        if (reader.ReadString() == WorldId && Multiplayer.TryGetPlayerLocation(sender, out int planet, out var position)) {
            ExplorationManager.SwitchChallengeToRoute(markId, position, planet);
        }
    });

    public static void RequestRoute(int markId) {
        if (NebulaMultiplayerModAPI.IsClient) {
            routeSender?.Send(writer => {
                writer.Write(markId);
                writer.Write(WorldId);
            });
        } else if (GameMain.mainPlayer != null) {
            ExplorationManager.SwitchChallengeToRoute(markId, GameMain.mainPlayer.uPosition, GameMain.mainPlayer.planetId);
        }
    }
}
