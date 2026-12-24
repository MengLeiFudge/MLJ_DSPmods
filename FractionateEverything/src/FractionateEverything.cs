using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using DSPCore;
using FE.Lifecycle;
using FE.Compatibility;
using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Items.Presentation;
using FE.Logic.Station;
using FE.UI.MainPanel;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE;

/// <summary>
/// FE 模组入口插件。
/// </summary>
[BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
[BepInDependency(DSPCorePlugin.PluginGuid)]
[BepInDependency(CheckPlugins.GUID)]
#if !FE_STANDALONE
[BepInDependency(TowerFactory.GUID)]
#endif
public class FractionateEverything : BaseUnityPlugin {
    #region 字段

    /// <summary>
    /// 指示分馏标签是第几页。新增物品的GridIndex需要根据页面来确定。
    /// </summary>
    public static int tab分馏;
    internal static TabSlot FractionationTab;
    public static string ModPath;
    public static readonly Harmony harmony = new(PluginInfo.PLUGIN_GUID);

    #endregion

    #region 配置

    private static ConfigFile configFile;
    private IDisposable productionRegistration;

    public void LoadConfig(ModContext mod) {
        configFile = Config;
        PermanentProfileStore.Bind(mod);
        MetadataExtraction.Bind(mod);
        FE.Logic.Civilization.Monument.MonumentCatalog.Bind(mod);

        CheckPlugins.DisableMessageBox = mod.OptionsSection("other").BindBool("DisableMessageBox", false,
            "Don't show messagebox when FractionateEverything loaded.");
        MainWindow.LoadConfig(Config);

        //清除无用项目
        Traverse.Create(Config).Property("OrphanedEntries").GetValue<Dictionary<ConfigDefinition, string>>().Clear();
        Config.Save();
    }

    public static void SaveConfig() {
        configFile.Save();
    }

    #endregion

    public void Awake() {
        InitLogger(Logger);
        var mod = DspCore.Bind(this);
        FeatureBootstrap.Mod = mod;
        mod.SetDisplayName("FE.ModTitle");
        mod.SetCompetitiveUploadBlocked(true);

        LoadTranslationsFromJson(mod);
        LoadConfig(mod);

        mod.Save.Register(Export, Import, options => {
            options.IntoOtherSave = IntoOtherSave;
            options.LegacyDspModSaveImport = new DspModSaveImport(Import) {
                BeforeGameImport = FE.Compatibility.LegacySave.LegacyProtoMigration.InspectLegacyBlock,
                MaxBlockBytes = 64L * 1024 * 1024,
            };
        });
        StationManager.RegisterBlueprints(mod);
        AdvancedRecipeSelectionSync.RegisterBlueprints(mod);

        var executingAssembly = mod.Assembly;
        ModPath = mod.RootPath;
        IconResources.Load(mod);

        NebulaMultiplayerModAPI.Compatible(mod);
        RegisterMultiplayerSync(mod);
        MoreMegaStructure.RegisterDspCoreHooks(mod);

        mod.Data(FeatureBootstrap.PreAddData);
        mod.DataFinalFixes(FE.Logic.Civilization.Monument.MonumentCatalog.RegisterSails);

        mod.Patch("fe.core", () => ApplyCorePatches(executingAssembly),
            o => o.Description = "FractionateEverything 核心运行与界面补丁");
        // 在 DSPCore 及兼容模组完成原型修改后，读取最终科技成本与配方基线。
        mod.DataPostLoad(_ => FeatureBootstrap.FinalAction(),
            o => o.After(OrbitalRing.GUID, MoreMegaStructure.GUID,
                "ProjectOrbitalRing.Compatibility.Gnimaerd.DSP.plugin.MoreMegaStructure"));
        Logic.DataCenter.Patches.ItemCountRedirectPatch.RegisterInventoryDisplay(mod);
        MainWindow.Init(mod);
        productionRegistration = Logic.Fractionation.FractionationProduction.Register(mod);
        Config.SettingChanged += OnSettingChanged;
    }

    private static void ApplyCorePatches(Assembly executingAssembly) {
        harmony.PatchAll(typeof(FE.Compatibility.LegacySave.LegacyProtoMigration));
        string checkPluginsNamespace = typeof(CheckPlugins).Namespace;
        foreach (Type type in executingAssembly.GetTypes()) {
            // Compatibility 内的类由自己 patch；PatchImpl 子类由自身 Enable 生命周期管理，避免双重打补丁。
            if (!type.IsClass
                || type.Namespace == null
                || (checkPluginsNamespace != null && type.Namespace.StartsWith(checkPluginsNamespace))
                || IsPatchImplSubclass(type)
                || Attribute.IsDefined(type, typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) {
                continue;
            }
            if (HasHarmonyPatchAttribute(type)) {
                harmony.PatchAll(type);
            }
        }
    }

    private static bool IsPatchImplSubclass(Type type) {
        for (Type current = type.BaseType; current != null; current = current.BaseType) {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(FE.Utils.PatchImpl<>)) {
                return true;
            }
        }
        return false;
    }

    private static bool HasHarmonyPatchAttribute(Type type) {
        if (Attribute.IsDefined(type, typeof(HarmonyAttribute), false)) {
            return true;
        }
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (MethodInfo method in type.GetMethods(flags)) {
            if (Attribute.IsDefined(method, typeof(HarmonyAttribute), false)) {
                return true;
            }
        }
        return false;
    }

    private static void OnSettingChanged(object sender, SettingChangedEventArgs args) =>
        FeatureBootstrap.NotifyProductionChanged();

    private void OnDestroy() {
        Config.SettingChanged -= OnSettingChanged;
        productionRegistration?.Dispose();
        productionRegistration = null;
        NebulaMultiplayerModAPI.Unsubscribe();
        MoreMegaStructure.UnregisterDspCoreHooks();
        FeatureBootstrap.Mod?.UnregisterInventoryDisplay();
        MainWindow.Shutdown();
    }

    private void Update() {
        MainWindow.OnInputUpdate();
        CivilizationModule.Tick();
    }

    #region 存档与联机设置接口实现

    /// <summary>
    /// 载入存档时执行。
    /// </summary>
    public void Import(BinaryReader r) {
        try {
            FeatureSaveRegistry.IntoOtherSave(forImport: true);
            int version = r.ReadInt32();
            if (version is 1 or 2) {
                // 2.2 的物理引用由 LegacyProtoMigration 转换，FE 业务从当前规则开始。
                if (r.BaseStream.CanSeek) {
                    r.BaseStream.Seek(0, SeekOrigin.End);
                }
                ResearchManager.InitializeVersion22State();
                CivilizationModule.AfterImport();
                VanillaRecipeManager.SyncRuntimeStateAfterImport();
                CivilizationModule.QueueVersion22Notice();
                return;
            }
            // 3.0 按标签和块长度恢复可读取的数据，顶层版本差异不阻断加载。
            FeatureSaveRegistry.Import(r);
        } finally {
            VanillaRecipeManager.EndImportSync();
            FeatureBootstrap.NotifyProductionChanged();
        }
    }

    /// <summary>
    /// 导出存档时执行。
    /// </summary>
    public void Export(BinaryWriter w) {
        w.Write(FeatureSaveRegistry.CurrentVersion);
        FeatureSaveRegistry.Export(w);
    }

    /// <summary>
    /// 新建存档或载入没有 FE 数据的存档时执行。
    /// </summary>
    public void IntoOtherSave() {
        if (NebulaMultiplayerModAPI.IsClient) {
            return;
        }
        FeatureSaveRegistry.IntoOtherSave();
        ResearchManager.InitializeGeneration3StarterState();
    }

    private void RegisterMultiplayerSync(ModContext mod) {
        mod.RegisterModSync(PluginInfo.PLUGIN_VERSION, options => {
            // 丰碑帆映射在原型加载完成后才确定，入房时校验协议和映射，磁盘存档保持原格式。
            options.ExportJoinState = writer => {
                writer.Write(NebulaMultiplayerModAPI.ProtocolVersion);
                writer.Write(Logic.Civilization.Monument.MonumentCatalog.IdentityHash);
                Export(writer);
            };
            options.ImportJoinState = reader => {
                if (reader.ReadInt32() != NebulaMultiplayerModAPI.ProtocolVersion
                    || reader.ReadString() != Logic.Civilization.Monument.MonumentCatalog.IdentityHash) {
                    throw new InvalidDataException("万物分馏联机协议或丰碑帆映射与主机不一致。请核对模组版本和矩阵配置。");
                }
                Import(reader);
            };
        });
    }

    #endregion
}
