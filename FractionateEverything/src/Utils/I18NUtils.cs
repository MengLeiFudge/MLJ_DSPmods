using DSPCore;
using FE.Lifecycle;

namespace FE.Utils;

public static partial class Utils {
    /// <summary>依赖检查和主插件共享 FE 的嵌入翻译表，由 DSPCore 按来源去重。</summary>
    public static void LoadTranslationsFromJson() {
        var report = FeatureBootstrap.Mod.Localization.LoadEmbedded("FE.Locale.translations.json",
            assembly: typeof(Utils).Assembly, fallback: "enUS", requiredLanguages: ["enUS", "zhCN", "frFR", "1031", "1041"]);
        if (report.AlreadyLoaded) { return; }
        foreach (var issue in report.Issues) {
            if (issue.Severity == TranslationIssueSeverity.Error) { LogError(issue); }
            else { LogWarning(issue); }
        }
        LogInfo($"{report.Source} 已注册 {report.RegisteredEntryCount}/{report.EntryCount} 条翻译，回退 {report.FallbackTextCount} 处。");
    }
}
