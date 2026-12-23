using DSPCore;
using FE.Lifecycle;
using FE.Logic.Items.Presentation;

namespace FE.Utils;

public static partial class Utils {
    /// <summary>从附属资源程序集加载 FE 八国语言翻译表，由 DSPCore 按来源去重。</summary>
    public static void LoadTranslationsFromJson(ModContext mod = null) {
        mod ??= FeatureBootstrap.Mod;
        if (mod == null) { return; }
        mod.UseResourceAssembly(IconResources.AssemblyFileName);
        mod.Localization.SetDefaultLanguage("zh-CN").Load("FE.Locale");
    }
}
