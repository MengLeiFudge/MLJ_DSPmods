using System.Reflection;
using DSPCore;
using FE.Lifecycle;
using FE.Logic.Items.Presentation;

namespace FE.Utils;

public static partial class Utils {
    /// <summary>依赖检查和主插件共享 FE 的附属资源程序集翻译表，由 DSPCore 按来源去重。</summary>
    public static void LoadTranslationsFromJson() => LoadTranslationsFromJson(null);

    /// <summary>从指定附属资源程序集按语言加载 FE 翻译表，由 DSPCore 按来源去重。</summary>
    public static void LoadTranslationsFromJson(Assembly resourceAssembly) {
        var mod = FeatureBootstrap.Mod;
        resourceAssembly ??= mod.LoadResourceAssembly(IconResources.AssemblyFileName);
        var report = mod.Localization.LoadEmbeddedByLanguage("FE.Locale.", resourceAssembly,
            defaultLanguage: "zh-CN", requiredLanguages: LocalizationTable.OfficialLanguages);
        if (report.AlreadyLoaded) { return; }
        foreach (var issue in report.Issues) {
            if (issue.Severity == TranslationIssueSeverity.Error) { LogError(issue); }
            else { LogWarning(issue); }
        }
        LogInfo($"{report.Source} 已注册 {report.RegisteredEntryCount}/{report.EntryCount} 条翻译，回退 {report.FallbackTextCount} 处。");
    }
}
