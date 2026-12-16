using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using DSPCore;
using FE.Configuration;
using UnityEngine;
using static DSPCore.GridDsl;
using static FE.Configuration.ModSettings;

namespace FE.UI.MainPanel.Setting;

/// <summary>
/// 主面板风格、快捷操作和物流阈值设置页面。
/// </summary>
public static class Miscellaneous {
    private static RectTransform settingsTab;

    private static UiSlider DownloadThresholdSlider;
    private static UiSlider UploadThresholdSlider;

    private static UIButton switchMainPanelButton;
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
            ChoiceComboBoxNode(LeftClickTakeCountEntry, pos: (1, 0)),
            ChoiceComboBoxNode(RightClickTakeCountEntry, pos: (2, 0)),
            ChoiceComboBoxNode(ExtractTargetEntry, pos: (3, 0)),
            ChoiceComboBoxNode(TakeItemPriorityEntry, pos: (4, 0)),
            LabeledSliderNode(DownloadThresholdTitle, DownloadThresholdEntry, new StationThresholdMapper(),
                tipTitle: DownloadThresholdTitle, tipContent: DownloadThresholdEntry.Tooltip,
                onSliderBuilt: s => { DownloadThresholdSlider = s; s.slider.wholeNumbers = true; }, pos: (5, 0)),
            LabeledSliderNode(UploadThresholdTitle, UploadThresholdEntry, new StationThresholdMapper(),
                tipTitle: UploadThresholdTitle, tipContent: UploadThresholdEntry.Tooltip,
                onSliderBuilt: s => { UploadThresholdSlider = s; s.slider.wholeNumbers = true; }, pos: (6, 0)),
        ];
        children.Add(CardTitleNode("界面与兼容", pos: (children.Count, 0)));
        children.Add(CheckBoxNode(EnableConfirmationDialogEntry, "启用确认弹窗", pos: (children.Count, 0)));
        children.Add(CheckBoxNode(EnablePackageLogisticEntry, "PackageLogistic兼容亚空间", pos: (children.Count, 0)));
        children.Add(ButtonNode(MainWindow.GetSwitchMainPanelButtonLabel(),
            onClick: () => MainWindow.SwitchMainPanelFrom(MainWindow.GetCurrentMainPanelType()),
            onBuilt: btn => {
                switchMainPanelButton = btn;
                RefreshSwitchMainPanelButtonLabel();
            }, pos: (children.Count, 0)));
        BuildLayout(wnd, trans, Grid(rows: [Px(UiPageLayout.HeaderHeight), 1], rowGap: UiPageLayout.Gap,
            children: [
                Header("设置", "FE.Settings.Summary", pos: (0, 0)),
                ContentCard(pos: (1, 0), rows: children.Select(_ => Px(48)).ToArray(), children: children),
            ]));
        UiTextStyle.ApplyTree(trans);
    }

    /// <summary>仅刷新正在显示的设置页。</summary>
    public static void UpdateUI() {
        if (settingsTab != null && settingsTab.gameObject.activeInHierarchy) {
            DownloadThresholdSlider.slider.interactable = DownloadThresholdEntry.EnabledWhen();
            UploadThresholdSlider.slider.interactable = UploadThresholdEntry.EnabledWhen();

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
        switchMainPanelButton.SetText(MainWindow.GetSwitchMainPanelButtonLabel());
    }

    /// <summary>标签与下拉框共享选项元数据，候选项和提示来自 ModSettings。</summary>
    private static LayoutLeaf ChoiceComboBoxNode(OptionEntry<string> option, (int, int)? pos = null) {
        return new LayoutLeaf {
            Pos = pos,
            ObjectName = "labeled-combo-node",
            BuildAction = (wnd, root) => {
                float cy = root.sizeDelta.y * 0.5f;
                var label = wnd.AddText2(0f, cy, root, option.DisplayName, UiPageLayout.BodyFontSize);
                float left = label.preferredWidth + 16f;
                float width = root.sizeDelta.x - left;
                if (!string.IsNullOrEmpty(option.Tooltip)) {
                    wnd.AddTipsButton2(root.sizeDelta.x - 24f, cy, root, option.DisplayName, option.Tooltip);
                    width -= 30f;
                }
                var combo = wnd.AddComboBox(left, cy, root, UiPageLayout.BodyFontSize).WithSize(width, 0).WithOptionEntry(option);
                // 非滚动页展开下拉框时，由原版置顶整行。
                combo.GetComponent<UIComboBox>().parentSibling = true;
            },
        };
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
