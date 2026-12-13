using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using CoreKeyAction = DSPCore.CoreKeyAction;
using CoreKeyBinds = DSPCore.KeyBinds;
using FE.UI.MainPanel.Civilization;
using FE.UI.MainPanel.ResourceInteraction;
using FE.Configuration;
using FE.UI.MainPanel.Shell.Analysis;
using FE.UI.MainPanel.Shell.MessageBox;
using FE.UI.MainPanel.Theme;
using FE.Logic.Civilization;
using UnityEngine;
using static FE.Utils.Utils;
using static FE.UI.Foundation.RectTransformUtils;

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
    private static bool _legacyConfigWinInitialized;
    private static MessageBoxMainPanelWindow _legacyConfigWin;
    private static bool _analysisMainWindowInitialized;
    private static AnalysisMainPanelWindow _analysisMainWindow;
    private static FEMainPanelType _boundStaticPageShell = FEMainPanelType.None;
    private static bool _builtSandboxMode;
    private static bool _builtWithCommunication;
    private static int _builtLanguageIndex = -1;
    private static bool sandboxMode = false;
    /// <summary>当前窗口创建时的通信资格；变化后必须重建目录与页面。</summary>
    private static bool openedWithCommunication;
    private static bool legacyPageCategoriesInitialized;
    private static bool legacyPageCategoriesSandboxMode;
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

    public static void Init() {
        MessageBoxMainPanelWindow.OnUICreated += CreateUI;
        MessageBoxMainPanelWindow.OnUpdateUI += UpdateUI;
        CoreKeyBinds.Register(
            id: "OpenFracCentre",
            ownerModGuid: PluginInfo.PLUGIN_GUID,
            displayName: "KEYOpenFracCentre",
            defaultKey: "Shift+F",
            callback: RequestTogglePanel,
            action: CoreKeyAction.Press,
            conflictGroup: PanelConflictGroup);

        CoreKeyBinds.Register(
            id: "SwitchFracCentreStyle",
            ownerModGuid: PluginInfo.PLUGIN_GUID,
            displayName: "KEYSwitchFracCentreStyle",
            defaultKey: "Ctrl+Shift+F",
            callback: RequestSwitchStyle,
            action: CoreKeyAction.Press,
            conflictGroup: PanelConflictGroup);
    }

    private static void RequestTogglePanel() {
        toggleRequested = true;
    }

    private static void RequestSwitchStyle() {
        switchStyleRequested = true;
    }

    private static void CreateUI(MessageBoxMainPanelWindow wnd, RectTransform trans) {
        foreach (MainWindowCategoryDefinition category in GetLegacyPageCategories()) {
            wnd.AddTabGroup(trans, category.CategoryName);
            foreach (MainWindowPageDefinition page in category.Pages) {
                RectTransform pageRoot = wnd.AddTab(trans, page.SubpageName);
                RectTransform designRoot = CreateLegacyDesignRoot(pageRoot);
                page.CreateUI(wnd, designRoot);
            }
        }
    }

    private static RectTransform CreateLegacyDesignRoot(RectTransform pageRoot) {
        var obj = new GameObject("legacy-design-root", typeof(RectTransform));
        RectTransform rect = obj.GetComponent<RectTransform>();
        NormalizeRectWithTopLeft(rect, LegacyContentGap, LegacyContentGap, pageRoot);
        rect.sizeDelta = new(PageLayout.DesignWidth, PageLayout.DesignHeight);
        return rect;
    }

    private static void UpdateUI() {
        foreach (MainWindowCategoryDefinition category in GetLegacyPageCategories()) {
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
            && openedWithCommunication != CivilizationRecoveryManager.HasDataCenterCommunication) {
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
        if (OpenedMainPanelType == FEMainPanelType.Legacy && _legacyConfigWin != null) {
            _legacyConfigWin.JumpToGroup(categoryName, internalTabIndex);
            RememberCurrentPageRouteFromLegacy();
        } else if (OpenedMainPanelType == FEMainPanelType.Analysis && _analysisMainWindow != null) {
            _analysisMainWindow.JumpToCategory(categoryName, internalTabIndex);
            RememberCurrentPageRouteFromAnalysis();
        }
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
        if (!IsMainPanelImplemented(panelType)) {
            return;
        }

        CloseAllMainPanels();
        openedWithCommunication = CivilizationRecoveryManager.HasDataCenterCommunication;
        switch (panelType) {
            case FEMainPanelType.Legacy:
                OpenLegacyMainPanel();
                OpenedMainPanelType = FEMainPanelType.Legacy;
                break;
            case FEMainPanelType.Analysis:
                OpenAnalysisMainPanel();
                OpenedMainPanelType = FEMainPanelType.Analysis;
                break;
        }

        if (openedWithCommunication) {
            ApplyCurrentPageRouteToOpenedPanel();
        } else {
            NavigateToPage("资料");
        }

    }

    private static bool IsMainPanelImplemented(FEMainPanelType panelType) {
        return panelType is FEMainPanelType.Legacy or FEMainPanelType.Analysis;
    }

    private static bool CanReuseMainPanelWindow(FEMainPanelType panelType) {
        int currentLang = Localization.CurrentLanguageIndex;
        if (_boundStaticPageShell != panelType
            || _builtSandboxMode != sandboxMode
            || _builtWithCommunication != openedWithCommunication
            || _builtLanguageIndex != currentLang) {
            return false;
        }
        return panelType switch {
            FEMainPanelType.Legacy => _legacyConfigWinInitialized && _legacyConfigWin != null,
            FEMainPanelType.Analysis => _analysisMainWindowInitialized && _analysisMainWindow != null,
            _ => false,
        };
    }

    private static void DestroyCachedMainPanelWindows() {
        if (_legacyConfigWin != null) {
            MessageBoxMainPanelWindow.DestroyInstance(_legacyConfigWin);
            _legacyConfigWin = null;
        }
        _legacyConfigWinInitialized = false;

        if (_analysisMainWindow != null) {
            AnalysisMainPanelWindow.DestroyInstance(_analysisMainWindow);
            _analysisMainWindow = null;
        }
        _analysisMainWindowInitialized = false;
        _boundStaticPageShell = FEMainPanelType.None;
    }

    private static void RecordMainPanelBuildContext(FEMainPanelType panelType) {
        _boundStaticPageShell = panelType;
        _builtSandboxMode = sandboxMode;
        _builtWithCommunication = openedWithCommunication;
        _builtLanguageIndex = Localization.CurrentLanguageIndex;
    }

    private static void OpenLegacyMainPanel() {
        sandboxMode = GameMain.sandboxToolsEnabled;
        RefreshLegacyPageCategories();
        if (!CanReuseMainPanelWindow(FEMainPanelType.Legacy)) {
            RecreateLegacyMainPanelWindow();
        }
        _legacyConfigWin?.Open();
    }

    private static void OpenAnalysisMainPanel() {
        sandboxMode = GameMain.sandboxToolsEnabled;
        RefreshAnalysisPageCategories();
        if (!CanReuseMainPanelWindow(FEMainPanelType.Analysis)) {
            RecreateAnalysisMainPanelWindow();
        }
        _analysisMainWindow?.OpenWindow();
    }

    /// <summary>
    /// 仅在首次打开或外壳/沙盒/通信资格/语言变化时重建旧版窗口；同状态重复开关直接复用实例。
    /// </summary>
    private static void RecreateLegacyMainPanelWindow() {
        DestroyCachedMainPanelWindows();

        _legacyConfigWinInitialized = true;
        _legacyConfigWin = MessageBoxMainPanelWindow.CreateInstance("FEMainWindow", "分馏数据中心");
        if (_legacyConfigWin != null) {
            _legacyConfigWin.OnFree += () => OnMainPanelWindowFreed(FEMainPanelType.Legacy);
            RecordMainPanelBuildContext(FEMainPanelType.Legacy);
        }
    }

    /// <summary>
    /// 仅在首次打开或外壳/沙盒/通信资格/语言变化时重建分析主窗口；同外壳重复按 Shift+F 直接复用。
    /// </summary>
    private static void RecreateAnalysisMainPanelWindow() {
        DestroyCachedMainPanelWindows();

        _analysisMainWindowInitialized = true;
        _analysisMainWindow = AnalysisMainPanelWindow.CreateInstance("FEAnalysisMainWindow", "分馏数据中心");
        if (_analysisMainWindow != null) {
            _analysisMainWindow.OnFree += () => OnMainPanelWindowFreed(FEMainPanelType.Analysis);
            RecordMainPanelBuildContext(FEMainPanelType.Analysis);
        }
    }

    private static void CloseAllMainPanels() {
        CaptureCurrentPageRouteFromOpenedPanel();
        CloseLegacyMainPanel();
        CloseAnalysisMainPanel();
        OpenedMainPanelType = FEMainPanelType.None;
    }

    private static void CloseLegacyMainPanel() {
        if (!_legacyConfigWinInitialized) {
            return;
        }

        if (_legacyConfigWin != null && _legacyConfigWin.active) {
            _legacyConfigWin._Close();
        }
    }

    private static void CloseAnalysisMainPanel() {
        if (!_analysisMainWindowInitialized) {
            return;
        }

        if (_analysisMainWindow != null && _analysisMainWindow.active) {
            _analysisMainWindow.CloseWindow();
        }
    }

    private static void RefreshOpenedMainPanelState() {
        if (_legacyConfigWinInitialized && _legacyConfigWin != null && _legacyConfigWin.active) {
            OpenedMainPanelType = FEMainPanelType.Legacy;
            return;
        }

        if (_analysisMainWindowInitialized && _analysisMainWindow != null && _analysisMainWindow.active) {
            OpenedMainPanelType = FEMainPanelType.Analysis;
            return;
        }

        // X、Esc与游戏统一关窗只触发Close，不一定触发Free；丢弃打开状态前保存旧窗口路由。
        CaptureCurrentPageRouteFromOpenedPanel();
        OpenedMainPanelType = FEMainPanelType.None;
    }

    private static void OnMainPanelWindowFreed(FEMainPanelType panelType) {
        if (OpenedMainPanelType != panelType) {
            return;
        }

        // 销毁窗口时在页面控件释放前补存路由。
        CaptureCurrentPageRouteFromOpenedPanel();
        OpenedMainPanelType = FEMainPanelType.None;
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

    private static void RefreshAnalysisPageCategories() {
        AnalysisPageCategories = MainWindowPageRegistry.GetCategories(FEMainPanelType.Analysis, sandboxMode);
    }

    private static IReadOnlyList<MainWindowCategoryDefinition> GetLegacyPageCategories() {
        if (!legacyPageCategoriesInitialized || legacyPageCategoriesSandboxMode != sandboxMode) {
            RefreshLegacyPageCategories();
        }

        return legacyPageCategories;
    }

    private static void RefreshLegacyPageCategories() {
        legacyPageCategories = MainWindowPageRegistry.GetCategories(FEMainPanelType.Legacy, sandboxMode);
        legacyPageCategoriesSandboxMode = sandboxMode;
        legacyPageCategoriesInitialized = true;
    }

    private static void CaptureCurrentPageRouteFromOpenedPanel() {
        switch (OpenedMainPanelType) {
            case FEMainPanelType.Legacy:
                RememberCurrentPageRouteFromLegacy();
                break;
            case FEMainPanelType.Analysis:
                RememberCurrentPageRouteFromAnalysis();
                break;
        }
    }

    private static void RememberCurrentPageRouteFromLegacy() {
        if (_legacyConfigWin != null
            && _legacyConfigWin.TryGetCurrentTabRoute(out string categoryName, out string subpageName)) {
            RememberCurrentPageRoute(categoryName, subpageName);
        }
    }

    private static void RememberCurrentPageRouteFromAnalysis() {
        if (_analysisMainWindow != null
            && _analysisMainWindow.TryGetCurrentPageRoute(out string categoryName, out string subpageName)) {
            RememberCurrentPageRoute(categoryName, subpageName);
        }
    }

    private static void RememberCurrentPageRoute(string categoryName, string subpageName) {
        if (string.IsNullOrEmpty(categoryName) || string.IsNullOrEmpty(subpageName)) {
            return;
        }

        currentPageCategoryName = categoryName;
        currentPageSubpageName = subpageName;
    }

    private static void ApplyCurrentPageRouteToOpenedPanel() {
        (currentPageCategoryName, currentPageSubpageName) =
            MainWindowPageRegistry.NormalizeRoute(currentPageCategoryName, currentPageSubpageName);

        switch (OpenedMainPanelType) {
            case FEMainPanelType.Legacy:
                if (_legacyConfigWin == null) {
                    return;
                }

                if (!_legacyConfigWin.JumpToPage(currentPageCategoryName, currentPageSubpageName)) {
                    _legacyConfigWin.JumpToGroup(currentPageCategoryName);
                    RememberCurrentPageRouteFromLegacy();
                }
                break;
            case FEMainPanelType.Analysis:
                if (_analysisMainWindow == null) {
                    return;
                }

                if (!_analysisMainWindow.JumpToPage(currentPageCategoryName, currentPageSubpageName)) {
                    _analysisMainWindow.JumpToCategory(currentPageCategoryName);
                    RememberCurrentPageRouteFromAnalysis();
                }
                break;
        }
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
