using DSPCore;
using FE.Logic.Civilization;

namespace FE.Compatibility.Nebula;

/// <summary>目标选择只传内容身份，资格、已知线索与共享状态由主机复核。</summary>
public static class AnalysisTargetSync {
    private const string Id = DspCoreSync.Prefix + "analysis-target";
    private static MultiplayerMessageSender sender;

    internal static void Register(ModContext mod) => sender = DspCoreSync.RegisterRequest(mod, Id, (reader, _) => {
        if (reader.ReadString() != ChallengeNetwork.WorldId) { return; }
        int item = reader.ReadInt32();
        string content = reader.ReadString();
        if (content.Length <= 256) { ResearchManager.SetAnalysisTarget(item, content); }
    });

    public static void SetTarget(int item, string content) {
        if (!Multiplayer.IsClient) {
            ResearchManager.SetAnalysisTarget(item, content);
            return;
        }
        sender?.Send(writer => {
            writer.Write(ChallengeNetwork.WorldId);
            writer.Write(item);
            writer.Write(content ?? "");
        });
    }
}
