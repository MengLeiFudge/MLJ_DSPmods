using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using DSPCore;
using FE.Compatibility.Nebula;
using FE.Configuration;
using FE.UI.Foundation;
using UnityEngine;
using UnityEngine.UI;
using static DSPCore.GridDsl;
using static FE.Configuration.ModSettings;

namespace FE.UI.MainPanel.Setting;

/// <summary>
/// 主面板风格、快捷操作和物流阈值设置页面。
/// </summary>
public static class Miscellaneous {
    private static RectTransform settingsTab;

    private static string[] ClickTakeCountsStr = ClickTakeCounts.Select(count => count.ToString()).ToArray();
    private static readonly string[] ExtractTargetStrs = ["提取到手上", "提取到背包"];

    private static readonly string[] TakeItemPriorityStrs = [
        "背包 -> 物流背包 -> 分馏亚空间",
        "背包 -> 分馏亚空间 -> 物流背包",
        "物流背包 -> 背包 -> 分馏亚空间",
        "物流背包 -> 分馏亚空间 -> 背包",
        "分馏亚空间 -> 背包 -> 物流背包",
        "分馏亚空间 -> 物流背包 -> 背包",
    ];

    private static UiSlider DownloadThresholdSlider;
    private static UiSlider UploadThresholdSlider;

    private static Text switchMainPanelText;
    private static Localizer switchMainPanelLocalizer;
    private static int switchMainPanelLanguage;
    public static int LeftClickTakeCount => ModSettings.LeftClickTakeCount;
    public static int RightClickTakeCount => ModSettings.RightClickTakeCount;
    public static bool ExtractToHand => ModSettings.ExtractToHand;
    public static int[] TakeItemPriority => ModSettings.TakeItemPriority;
    public static float DownloadThreshold => ModSettings.DownloadThreshold;
    public static float UploadThreshold => ModSettings.UploadThreshold;
    public static bool EnableConfirmationDialog => ModSettings.EnableConfirmationDialog;
    public static bool EnablePackageLogistic => ModSettings.EnablePackageLogistic;

    /// <summary>保留既有公开配置入口；实际配置由 ModSettings 持有。</summary>
    public static void LoadConfig(ConfigFile configFile) => ModSettings.LoadConfig(configFile);

    /// <summary>在同一页面分组展示存取、界面与兼容设置。</summary>
    /// <param name="wnd">面板外壳。</param>
    /// <param name="trans">页面父节点。</param>
    public static void CreateUI(UiWindow wnd, RectTransform trans) {
        settingsTab = trans;
        List<LayoutNode> children = [
            CardTitleNode("亚空间存取", pos: (0, 0)),
            LabeledComboBoxNode("左键单击时提取几组物品", ClickTakeCountsStr, LeftClickTakeCountEntry, pos: (1, 0)),
            LabeledComboBoxNode("右键单击时提取几组物品", ClickTakeCountsStr, RightClickTakeCountEntry, pos: (2, 0)),
            LabeledComboBoxNode("物品提取目标", ExtractTargetStrs, ExtractTargetEntry, pos: (3, 0)),
            LabeledComboBoxNode("物品消耗顺序", TakeItemPriorityStrs, TakeItemPriorityEntry,
                tipTitle: "物品消耗顺序", tipContent: "物品消耗顺序说明", pos: (4, 0)),
            LabeledSliderNode(DownloadThresholdTitle, DownloadThresholdEntry, new StationThresholdMapper(), "P0",
                tipTitle: DownloadThresholdTitle, tipContent: "物流交互站开始下载阈值说明",
                onSliderBuilt: s => { DownloadThresholdSlider = s; s.slider.wholeNumbers = true; }, pos: (5, 0)),
            LabeledSliderNode(UploadThresholdTitle, UploadThresholdEntry, new StationThresholdMapper(), "P0",
                tipTitle: UploadThresholdTitle, tipContent: "物流交互站开始上传阈值说明",
                onSliderBuilt: s => { UploadThresholdSlider = s; s.slider.wholeNumbers = true; }, pos: (6, 0)),
        ];
        children.Add(CardTitleNode("界面与兼容", pos: (children.Count, 0)));
        children.Add(OptionControls.CheckBox(wnd, EnableConfirmationDialogEntry, "启用确认弹窗", pos: (children.Count, 0)));
        children.Add(OptionControls.CheckBox(wnd, EnablePackageLogisticEntry, "PackageLogistic兼容亚空间", pos: (children.Count, 0)));
        children.Add(ButtonNode(MainWindow.GetSwitchMainPanelButtonLabel(),
            onClick: () => MainWindow.SwitchMainPanelFrom(MainWindow.GetCurrentMainPanelType()),
            onBuilt: btn => {
                Transform label = btn.transform.Find("button-text");
                switchMainPanelText = label?.GetComponent<Text>();
                switchMainPanelLocalizer = label?.GetComponent<Localizer>();
                RefreshSwitchMainPanelButtonLabel();
            }, pos: (children.Count, 0)));
        CreateSettingsLayout(wnd, trans, "设置", "FE.Settings.Summary".Translate(), children);
        UiTextStyle.ApplyGrid(trans);
    }

    /// <summary>按组标题与设置行排版，沿用既有控件与文字样式。</summary>
    /// <param name="wnd">外壳。</param>
    /// <param name="parent">页面父节点。</param>
    /// <param name="title">页面标题。</param>
    /// <param name="summary">页头提示。</param>
    /// <param name="children">按行排列的设置项。</param>
    private static void CreateSettingsLayout(UiWindow wnd, RectTransform parent, string title, string summary,
        IReadOnlyList<LayoutNode> children) {
        BuildLayout(wnd, parent, Grid(rows: [Px(UiPageLayout.HeaderHeight), 1], rowGap: UiPageLayout.Gap,
            children: [
                Header(title, pos: (0, 0), onBuilt: refs => refs.Summary.text = summary),
                ContentCard(pos: (1, 0), rows: children.Select(_ => Px(48)).ToArray(), children: children),
            ]));
    }

    /// <summary>仅刷新正在显示的设置页。</summary>
    public static void UpdateUI() {
        if (settingsTab != null && settingsTab.gameObject.activeInHierarchy) {
            bool isMultiplayer = NebulaMultiplayerModAPI.IsMultiplayerActive;
            DownloadThresholdSlider.slider.interactable = !isMultiplayer;
            UploadThresholdSlider.slider.interactable = !isMultiplayer;

            if (switchMainPanelLanguage != Localization.CurrentLanguageIndex) {
                RefreshSwitchMainPanelButtonLabel();
            }
        }
    }

    public static void ShowQuestion(string title, string content, Action onConfirm, Action onCancel = null) {
        if (!EnableConfirmationDialog) {
            onConfirm?.Invoke();
            return;
        }
        UIMessageBox.Show(title, content, "确定".Translate(), "取消".Translate(), UIMessageBox.QUESTION,
            () => onConfirm?.Invoke(), () => onCancel?.Invoke());
    }

    private static void RefreshSwitchMainPanelButtonLabel() {
        switchMainPanelLanguage = Localization.CurrentLanguageIndex;
        string label = MainWindow.GetSwitchMainPanelButtonLabel();
        string translation = label.Translate();
        if (switchMainPanelLocalizer != null) {
            switchMainPanelLocalizer.stringKey = label;
            switchMainPanelLocalizer.translation = translation;
        }
        if (switchMainPanelText != null) {
            switchMainPanelText.text = translation;
        }
    }

    /// <summary>物流交互站的两个阈值滑条使用同一组档位。</summary>
    private class StationThresholdMapper() : UiWindow.RangeValueMapper<float>(1, ThresholdStepCount - 1) {
        public override float IndexToValue(int index) => GetThresholdValue(index);
        public override int ValueToIndex(float value) => GetThresholdStep(value);
    }

    #region 模组存档接口实现

    /// <summary>保留既有公开存档入口和块格式。</summary>
    public static void Import(BinaryReader r) => ModSettings.Import(r);

    /// <summary>保留既有公开存档入口和块格式。</summary>
    public static void Export(BinaryWriter w) => ModSettings.Export(w);

    public static void IntoOtherSave() { }

    #endregion
}
