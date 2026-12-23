using System.IO;
using DSPCore;
using FE.Logic.Civilization.Monument;

namespace FE.Compatibility.Nebula;

/// <summary>星系“分馏丰碑”巨构身份由主机核对解锁条件与空框架后切换并同步，客户端不自行修改。</summary>
public static class MonumentNetwork {
    private const string Id = DspCoreSync.Prefix + "monument-star";
    private static MultiplayerMessageSender requestSender;
    private static PacketSender updateSender;

    internal static void Register(ModContext mod) {
        requestSender = DspCoreSync.RegisterRequest(mod, Id, (reader, sender) => {
            MonumentStarPacket packet = Read(reader);
            if (packet.Reply || packet.World != ChallengeNetwork.WorldId) { return; }
            packet.Requester = sender;
            Execute(packet);
        });
        updateSender = DspCoreSync.RegisterUpdate(mod, Id, reader => {
            MonumentStarPacket packet = Read(reader);
            if (packet.Reply && packet.World == ChallengeNetwork.WorldId) { Apply(packet); }
        });
    }

    private static MonumentStarPacket Read(BinaryReader reader) => new() {
        World = reader.ReadString(), Star = reader.ReadInt32(), Enabled = reader.ReadBoolean(),
        Requester = reader.ReadInt32(), Reply = reader.ReadBoolean(), Success = reader.ReadBoolean(),
        ErrorKey = reader.ReadString(),
    };

    private static void Write(BinaryWriter writer, MonumentStarPacket packet) {
        writer.Write(packet.World);
        writer.Write(packet.Star);
        writer.Write(packet.Enabled);
        writer.Write(packet.Requester);
        writer.Write(packet.Reply);
        writer.Write(packet.Success);
        writer.Write(packet.ErrorKey ?? "");
    }

    public static void RequestMonumentStar(int starId, bool enabled) {
        if (starId <= 0) { return; }
        var packet = new MonumentStarPacket {
            World = ChallengeNetwork.WorldId,
            Star = starId,
            Enabled = enabled,
            Requester = NebulaMultiplayerModAPI.LocalOwner,
        };
        if (Multiplayer.IsClient) { requestSender?.Send(w => Write(w, packet)); }
        else { Execute(packet); }
    }

    internal static void Execute(MonumentStarPacket packet) {
        packet.Success = MonumentManager.TrySetMonumentStar(packet.Star, packet.Enabled, out string errorKey);
        packet.ErrorKey = errorKey ?? "";
        packet.Reply = true;
        Apply(packet);
        if (Multiplayer.IsHost) { updateSender?.Send(w => Write(w, packet)); }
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
