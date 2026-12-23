using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using DSPCore;
using FE.Configuration;
using FE.Lifecycle;
using FE.Logic.Civilization;
using FE.UI.MainPanel.Civilization;
using FE.UI.MainPanel.ResourceInteraction;
using FE.UI.MainPanel.Shell.Analysis;
using FE.UI.MainPanel.Shell.MessageBox;
using FE.UI.MainPanel.Theme;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.UI.MainPanel;

/// <summary>
/// FE 双主面板的打开、切换、导航和状态持久化入口。
/// </summary>
public static class MainWindow {
    private const string MainPanelSelectionBlockTag = "MainPanelSelection";
    private const float LegacyContentGap = 10f;
    /// <summary>原版按键冲突组：移动、飞行、航行、建造模式 1 与键盘键位。</summary>
    private const int PanelConflictGroup = 1 | 256 | 512 | 4 | 2048;
    private static bool toggleRequested;
    private static bool switchStyleRequested;
    // 两种外壳共享静态页面控件，同一时间只保留一个窗口。
    private static UiWindow panel;
    private static (FEMainPanelType Shell, bool Sandbox, bool Communication, int Language) builtFor;
    private static IReadOnlyList<MainWindowCategoryDefinition> legacyPageCategories = [];
    public static IReadOnlyList<MainWindowCategoryDefinition> AnalysisPageCategories { get; private set; } = [];

    public static FEMainPanelType SelectedMainPanelType { get; private set; } = FEMainPanelType.Analysis;
    public static FEMainPanelType OpenedMainPanelType { get; private set; } = FEMainPanelType.None;
    private static string currentPageCategoryName;
    private static string currentPageSubpageName;

    public static void LoadConfig(ConfigFile configFile) {
        ItemInteraction.LoadConfig(configFile);
        ModSettings.LoadConfig(configFile);
    }

    public static void Init(ModContext mod) {
        MessageBoxMainPanelWindow.OnUICreated += CreateUI;
        MessageBoxMainPanelWindow.OnUpdateUI += UpdateUI;
        mod.BindKey(
            id: "OpenFracCentre",
            displayName: "KEYOpenFracCentre",
            defaultKey: "Shift+F",
            callback: RequestTogglePanel,
            configure: options => {
                options.Action = CoreKeyAction.Press;
                options.ConflictGroup = PanelConflictGroup;
            });

        mod.BindKey(
            id: "SwitchFracCentreStyle",
            displayName: "KEYSwitchFracCentreStyle",
            defaultKey: "Ctrl+Shift+F",
            callback: RequestSwitchStyle,
            configure: options => {
                options.Action = CoreKeyAction.Press;
                options.ConflictGroup = PanelConflictGroup;
            });
    }

    internal static void Shutdown() {
        MessageBoxMainPanelWindow.OnUICreated -= CreateUI;
        MessageBoxMainPanelWindow.OnUpdateUI -= UpdateUI;
        DestroyCachedMainPanelWindows();
    }

    private static void RequestTogglePanel() {
        toggleRequested = true;
    }

    private static void RequestSwitchStyle() {
        switchStyleRequested = true;
    }

    private static void CreateUI(MessageBoxMainPanelWindow wnd, RectTransform trans) {
        foreach (MainWindowCategoryDefinition category in legacyPageCategories) {
            wnd.AddGroup(trans, category.CategoryName);
            foreach (MainWindowPageDefinition page in category.Pages) {
                RectTransform pageRoot = wnd.AddPage(trans, page.SubpageName);
                RectTransform designRoot = CreateLegacyDesignRoot(pageRoot);
                page.CreateUI(wnd, designRoot);
            }
        }
    }

    private static RectTransform CreateLegacyDesignRoot(RectTransform pageRoot) {
        var obj = new GameObject("legacy-design-root", typeof(RectTransform));
        RectTransform rect = FeUiStyle.NormalizeRectWithTopLeft(obj.transform, LegacyContentGap, LegacyContentGap, pageRoot);
        rect.sizeDelta = new(FeUiStyle.DesignWidth, FeUiStyle.DesignHeight);
        return rect;
    }

    private static void UpdateUI() {
        foreach (MainWindowCategoryDefinition category in legacyPageCategories) {
            foreach (MainWindowPageDefinition page in category.Pages) {
                page.UpdateUI();
            }
        }
    }

    public static void OnInputUpdate() {
        bool toggle = toggleRequested;
        bool switchStyle = switchStyleRequested;
        toggleRequested = switchStyleRequested = false;
        RefreshOpenedMainPanelState();

        if (GameMain.isPaused
            || !GameMain.isRunning
            || GameMain.isFullscreenPaused
            || GameMain.mainPlayer == null) {
            ExplorationSignalHud.Update();
            CloseAllMainPanels();
            return;
        }
        ExplorationSignalHud.Update();
        if (OpenedMainPanelType != FEMainPanelType.None
            && builtFor.Communication != CivilizationRecoveryManager.HasDataCenterCommunication) {
            OpenMainPanel(OpenedMainPanelType);
        }
        if (VFInput.inputing) {
            return;
        }

        if (toggle) {
            if (OpenedMainPanelType == FEMainPanelType.None) {
                OpenSelectedMainPanel();
            } else {
                CloseAllMainPanels();
            }
            return;
        }

        if (switchStyle) {
            if (OpenedMainPanelType != FEMainPanelType.None) {
                SwitchMainPanelFrom(OpenedMainPanelType);
            }
        }
    }

    public static FEMainPanelType GetCurrentMainPanelType() {
        return OpenedMainPanelType != FEMainPanelType.None
            ? OpenedMainPanelType
            : NormalizeMainPanelSelection(SelectedMainPanelType);
    }

    public static void SelectMainPanel(FEMainPanelType panelType) {
        if (panelType is FEMainPanelType.Legacy or FEMainPanelType.Analysis) {
            SelectedMainPanelType = panelType;
        }
    }

    public static string GetSwitchMainPanelButtonLabel(FEMainPanelType currentPanelType) {
        return NormalizeMainPanelSelection(currentPanelType) == FEMainPanelType.Analysis
            ? "切换到旧版主面板"
            : "切换到分析主面板";
    }

    public static string GetSwitchMainPanelButtonLabel() {
        return GetSwitchMainPanelButtonLabel(GetCurrentMainPanelType());
    }

    public static void SwitchMainPanelFrom(FEMainPanelType currentPanelType) {
        SelectMainPanel(NormalizeMainPanelSelection(currentPanelType));
        SwitchSelectedMainPanelAndOpen();
    }

    public static void NavigateToPage(string categoryName, int internalTabIndex = 0) {
        if (!CivilizationRecoveryManager.HasDataCenterCommunication) {
            categoryName = "资料";
            internalTabIndex = 0;
        }
        if (OpenedMainPanelType == FEMainPanelType.None || panel == null) { return; }
        if (panel is UiSidebarWindow sidebar) { sidebar.JumpToGroup(categoryName, internalTabIndex); }
        if (panel is UiDualNavWindow analysis) { analysis.JumpToCategory(categoryName, internalTabIndex); }
        CaptureCurrentPageRouteFromOpenedPanel();
    }

    private static FEMainPanelType NormalizeMainPanelSelection(FEMainPanelType panelType) {
        return panelType is FEMainPanelType.Legacy or FEMainPanelType.Analysis
            ? panelType
            : FEMainPanelType.Analysis;
    }

    public static void OpenSelectedMainPanel() {
        OpenMainPanel(SelectedMainPanelType);
    }

    public static void ToggleSelectedMainPanel() {
        if (OpenedMainPanelType == SelectedMainPanelType) {
            CloseAllMainPanels();
            return;
        }
        OpenSelectedMainPanel();
    }

    public static void SwitchSelectedMainPanelAndOpen() {
        SelectedMainPanelType = SelectedMainPanelType == FEMainPanelType.Legacy
            ? FEMainPanelType.Analysis
            : FEMainPanelType.Legacy;
        OpenSelectedMainPanel();
    }

    private static void OpenMainPanel(FEMainPanelType panelType) {
        if (panelType is not (FEMainPanelType.Legacy or FEMainPanelType.Analysis)) { return; }
        CloseAllMainPanels();
        bool sandbox = GameMain.sandboxToolsEnabled;
        bool communication = CivilizationRecoveryManager.HasDataCenterCommunication;
        var context = (panelType, sandbox, communication, Localization.CurrentLanguageIndex);
        if (panel == null || builtFor != context) {
            DestroyCachedMainPanelWindows();
            var categories = MainWindowPageRegistry.GetCategories(panelType, sandbox);
            if (panelType == FEMainPanelType.Legacy) {
                legacyPageCategories = categories;
                panel = FeatureBootstrap.Mod.CreateWindow<MessageBoxMainPanelWindow>("FEMainWindow", "分馏数据中心");
            } else {
                AnalysisPageCategories = categories;
                panel = FeatureBootstrap.Mod.CreateWindow<AnalysisMainPanelWindow>("FEAnalysisMainWindow", "分馏数据中心");
            }
            if (panel == null) { return; }
            builtFor = context;
            panel.OnFree += OnMainPanelWindowFreed;
        }
        panel.Open();
        OpenedMainPanelType = panelType;
        if (communication) {
            ApplyCurrentPageRouteToOpenedPanel();
        } else {
            NavigateToPage("资料");
        }
    }

    private static void DestroyCachedMainPanelWindows() {
        panel?.DestroyWindow();
        panel = null;
    }

    private static void CloseAllMainPanels() {
        CaptureCurrentPageRouteFromOpenedPanel();
        if (panel != null && panel.active) { panel.Close(); }
        OpenedMainPanelType = FEMainPanelType.None;
    }

    private static void RefreshOpenedMainPanelState() {
        if (panel != null && panel.active) {
            OpenedMainPanelType = builtFor.Shell;
            return;
        }
        // X、Esc 和游戏统一关窗只触发 Close，丢弃打开状态前保存路由。
        CaptureCurrentPageRouteFromOpenedPanel();
        OpenedMainPanelType = FEMainPanelType.None;
    }

    private static void OnMainPanelWindowFreed() {
        CaptureCurrentPageRouteFromOpenedPanel();
        OpenedMainPanelType = FEMainPanelType.None;
        panel = null;
    }

    private static void ImportMainPanelSelection(BinaryReader r) {
        SelectedMainPanelType = NormalizeMainPanelSelection((FEMainPanelType)r.ReadInt32());
    }

    private static void ExportMainPanelSelection(BinaryWriter w) {
        w.Write((int)NormalizeMainPanelSelection(SelectedMainPanelType));
    }

    private static void IntoOtherSaveMainPanelSelection() {
        DestroyCachedMainPanelWindows();
        SelectedMainPanelType = FEMainPanelType.Analysis;
        OpenedMainPanelType = FEMainPanelType.None;
        currentPageCategoryName = null;
        currentPageSubpageName = null;
    }

    private static void CaptureCurrentPageRouteFromOpenedPanel() {
        if (OpenedMainPanelType == FEMainPanelType.None || panel == null) { return; }
        string category = null, page = null;
        bool found = panel switch {
            UiSidebarWindow sidebar => sidebar.TryGetCurrentPageRoute(out category, out page),
            UiDualNavWindow analysis => analysis.TryGetCurrentPageRoute(out category, out page),
            _ => false,
        };
        if (found && !string.IsNullOrEmpty(category) && !string.IsNullOrEmpty(page)) {
            currentPageCategoryName = category;
            currentPageSubpageName = page;
        }
    }

    private static void ApplyCurrentPageRouteToOpenedPanel() {
        (currentPageCategoryName, currentPageSubpageName) =
            MainWindowPageRegistry.NormalizeRoute(currentPageCategoryName, currentPageSubpageName);
        bool found = panel switch {
            UiSidebarWindow sidebar => sidebar.JumpToPage(currentPageCategoryName, currentPageSubpageName),
            UiDualNavWindow analysis => analysis.JumpToPage(currentPageCategoryName, currentPageSubpageName),
            _ => false,
        };
        if (!found) { NavigateToPage(currentPageCategoryName); }
    }

    #region 模组存档接口实现

    public static void Import(BinaryReader r) {
        r.ReadBlocks(
            (MainPanelSelectionBlockTag, ImportMainPanelSelection),
            ("MainPanelPage", page => page.ReadBlocks(
                ("Category", field => currentPageCategoryName = field.ReadString()),
                ("Subpage", field => currentPageSubpageName = field.ReadString()))),
            ("ItemInteraction", ItemInteraction.Import),
            ("Miscellaneous", ModSettings.Import)
        );
    }

    public static void Export(BinaryWriter w) {
        CaptureCurrentPageRouteFromOpenedPanel();
        w.WriteBlocks(
            (MainPanelSelectionBlockTag, ExportMainPanelSelection),
            ("MainPanelPage", page => page.WriteBlocks(
                ("Category", field => field.Write(currentPageCategoryName ?? string.Empty)),
                ("Subpage", field => field.Write(currentPageSubpageName ?? string.Empty)))),
            ("ItemInteraction", ItemInteraction.Export),
            ("Miscellaneous", ModSettings.Export)
        );
    }

    public static void IntoOtherSave() {
        ExplorationDetector.Reset();
        IntoOtherSaveMainPanelSelection();
        ItemInteraction.IntoOtherSave();
    }

    #endregion
}
