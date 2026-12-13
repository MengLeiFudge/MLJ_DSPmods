using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BuildBarTool;
using CommonAPI;
using CommonAPI.Systems;
using CommonAPI.Systems.ModLocalization;
using crecheng.DSPModSave;
using FE.Lifecycle;
using FE.Compatibility;
using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Items.Presentation;
using FE.UI.Foundation.Window;
using FE.UI.MainPanel;
using HarmonyLib;
using NebulaAPI;
using NebulaAPI.Interfaces;
using xiaoye97;
using static FE.Utils.Utils;

namespace FE;

/// <summary>
/// FE 模组入口插件。
/// </summary>
[BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
[BepInDependency(LDBToolPlugin.MODGUID)]
[BepInDependency(DSPModSavePlugin.MODGUID)]
[BepInDependency(CommonAPIPlugin.GUID)]
[BepInDependency(BuildBarToolPlugin.GUID)]
[BepInDependency(NebulaModAPI.API_GUID)]
[BepInDependency(CheckPlugins.GUID)]
[BepInDependency(TowerFactory.GUID)]
[BepInDependency(AchievementsEnabler.GUID)]
[CommonAPISubmoduleDependency(nameof(CustomKeyBindSystem), nameof(ProtoRegistry), nameof(TabSystem),
    nameof(LocalizationModule), nameof(PickerExtensionsSystem))]
public class FractionateEverything : BaseUnityPlugin, IModCanSave, IMultiplayerModWithSettings {
    #region 字段

    /// <summary>
    /// 原版分馏科技图标，主要用于标签页。暂时无图标的新增科技也可以临时使用它作为图标路径。
    /// </summary>
    public const string Tech1134IconPath = "Icons/Tech/1134";
    /// <summary>
    /// 指示分馏标签是第几页。新增物品的GridIndex需要根据页面来确定。
    /// </summary>
    public static int tab分馏;
    public static string ModPath;
    public static readonly Harmony harmony = new(PluginInfo.PLUGIN_GUID);

    #endregion

    #region 配置

    private static ConfigFile configFile;

    public void LoadConfig() {
        configFile = Config;
        PermanentProfileStore.Bind(Config);
        MetadataExtraction.Bind(Config);
        FE.Logic.Civilization.Monument.MonumentCatalog.Bind(Config);

        CheckPlugins.DisableMessageBox = Config.Bind("other", "DisableMessageBox", false,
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
        using (ProtoRegistry.StartModLoad(PluginInfo.PLUGIN_GUID)) {
            InitLogger(Logger);

            LoadTranslationsFromJson();

            LoadConfig();

            tab分馏 = TabSystem.RegisterTab($"{PluginInfo.PLUGIN_GUID}:{PluginInfo.PLUGIN_GUID}Tab",
                new("分馏页面".Translate(), Tech1134IconPath));

            var executingAssembly = Assembly.GetExecutingAssembly();
            ModPath = Path.GetDirectoryName(executingAssembly.Location);
            IconResources.Load(ModPath);

            NebulaModAPI.RegisterPackets(executingAssembly);

            //加载顺序：
            //LDBTool.PreAddDataAction
            //VFPreload
            //  模型预加载
            //  物品预加载
            //  配方预加载
            //  科技预加载
            //  物品初始化
            //  模型初始化
            //  配方初始化
            //  RaycastLogic.LoadStatic
            //  第二阶段科技预加载
            //LDBTool.PostAddDataAction

            LDBTool.PreAddDataAction += FeatureBootstrap.PreAddData;
            LDBTool.PostAddDataAction += FeatureBootstrap.PostAddData;

            harmony.PatchAll(typeof(FE.Compatibility.LegacySave.LegacyProtoMigration));
            string CheckPluginsNamespace = typeof(CheckPlugins).Namespace;
            foreach (Type type in executingAssembly.GetTypes()) {
                // Compatibility 内的类由自己 patch；PatchImpl 子类由自身 Enable 生命周期管理，避免双重打补丁。
                if (!type.IsClass
                    || type.Namespace == null
                    || (CheckPluginsNamespace != null && type.Namespace.StartsWith(CheckPluginsNamespace))
                    || IsPatchImplSubclass(type)
                    || Attribute.IsDefined(type, typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) {
                    continue;
                }
                if (HasHarmonyPatchAttribute(type)) {
                    harmony.PatchAll(type);
                }
            }
            // 在LDBTool及兼容模组完成原型修改后，读取最终科技成本与配方基线。
            harmony.Patch(
                AccessTools.Method(typeof(VFPreload), nameof(VFPreload.InvokeOnLoadWorkEnded)),
                null,
                new(typeof(FeatureBootstrap), nameof(FeatureBootstrap.FinalAction)) {
                    after = [LDBToolPlugin.MODGUID, "org.ProfessorCat305.OrbitalRing",
                        "Gnimaerd.DSP.plugin.MoreMegaStructure",
                        "ProjectOrbitalRing.Compatibility.Gnimaerd.DSP.plugin.MoreMegaStructure"],
                    priority = Priority.Last
                }
            );
            MainWindow.Init();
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

    private void Start() {
        MyWindowManager.InitBaseObjects();
        MyWindowManager.Enable(true);
    }

    private void OnDestroy() {
        MyWindowManager.Enable(false);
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
        // 联机时客户端会先执行Import（源于Nebula），再执行IntoOtherSave（源于DSPModSave），所以客户端需要跳过
        if (NebulaMultiplayerModAPI.IsClient) {
            return;
        }
        FeatureSaveRegistry.IntoOtherSave();
        ResearchManager.InitializeGeneration3StarterState();
    }

    /// <inheritdoc />
    public string Version => $"{PluginInfo.PLUGIN_VERSION}.{NebulaMultiplayerModAPI.ProtocolVersion}.{FE.Logic.Civilization.Monument.MonumentCatalog.IdentityHash}";

    public bool CheckVersion(string hostVersion, string clientVersion) {
        return hostVersion.Equals(clientVersion);
    }

    #endregion
}
