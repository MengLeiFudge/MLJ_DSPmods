using FE.Logic.Civilization.Monument;
using NebulaAPI;
using NebulaAPI.Networking;
using NebulaAPI.Packets;
using static FE.Utils.Utils;

namespace FE.Compatibility.Nebula;

/// <summary>星系“分馏丰碑”巨构身份由主机核对解锁条件与空框架后切换并同步，客户端不自行修改。</summary>
public static class MonumentNetwork {
    public static void RequestMonumentStar(int starId, bool enabled) {
        if (starId <= 0) { return; }
        var packet = new MonumentStarPacket {
            World = ChallengeNetwork.WorldId,
            Star = starId,
            Enabled = enabled,
            Requester = NebulaMultiplayerModAPI.LocalOwner,
        };
        if (NebulaMultiplayerModAPI.IsClient) { NebulaModAPI.MultiplayerSession.Network.SendPacket(packet); }
        else { Execute(packet); }
    }

    internal static void Execute(MonumentStarPacket packet) {
        packet.Success = MonumentManager.TrySetMonumentStar(packet.Star, packet.Enabled, out string errorKey);
        packet.ErrorKey = errorKey ?? "";
        packet.Reply = true;
        Apply(packet);
        if (NebulaModAPI.IsMultiplayerActive) { NebulaModAPI.MultiplayerSession.Network.SendPacket(packet); }
    }

    internal static void Apply(MonumentStarPacket packet) {
        if (!packet.Success) {
            if (packet.Requester == NebulaMultiplayerModAPI.LocalOwner && !string.IsNullOrEmpty(packet.ErrorKey)) {
                UIRealtimeTip.Popup(packet.ErrorKey.Translate(), true);
            }
            return;
        }
        if (NebulaMultiplayerModAPI.IsClient) {
            MonumentManager.ApplyMonumentStarFromHost(packet.Star, packet.Enabled);
        }
        MonumentEditorUI.RefreshCurrentEditor();
    }
}

public sealed class MonumentStarPacket {
    public string World { get; set; }
    public int Star { get; set; }
    public bool Enabled { get; set; }
    public int Requester { get; set; }
    public bool Reply { get; set; }
    public bool Success { get; set; }
    public string ErrorKey { get; set; }
}

[RegisterPacketProcessor]
public sealed class MonumentStarProcessor : BasePacketProcessor<MonumentStarPacket> {
    public override void ProcessPacket(MonumentStarPacket packet, INebulaConnection connection) {
        if (packet == null || packet.World != ChallengeNetwork.WorldId) { return; }
        if (IsHost) {
            var player = NebulaMultiplayerModAPI.GetPlayer(connection);
            if (packet.Reply || player == null) { return; }
            packet.Requester = player.PlayerId;
            MonumentNetwork.Execute(packet);
        } else if (packet.Reply) {
            MonumentNetwork.Apply(packet);
        }
    }
}
