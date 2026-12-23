using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using DSPCore;
using FE.Configuration;
using FE.UI.MainPanel.Theme;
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
            FeUiStyle.CardTitleNode("亚空间存取").At(0, 0),
            ChoiceComboBoxNode(LeftClickTakeCountTitle, LeftClickTakeCountEntry).At(1, 0),
            ChoiceComboBoxNode(RightClickTakeCountTitle, RightClickTakeCountEntry).At(2, 0),
            ChoiceComboBoxNode(ExtractTargetTitle, ExtractTargetEntry).At(3, 0),
            ChoiceComboBoxNode(TakeItemPriorityTitle, TakeItemPriorityEntry, TakeItemPriorityTooltip).At(4, 0),
            LabeledSliderNode(DownloadThresholdTitle, DownloadThresholdEntry, DownloadThresholdTooltip,
                s => { DownloadThresholdSlider = s; s.Slider.wholeNumbers = true; }).At(5, 0),
            LabeledSliderNode(UploadThresholdTitle, UploadThresholdEntry, UploadThresholdTooltip,
                s => { UploadThresholdSlider = s; s.Slider.wholeNumbers = true; }).At(6, 0),
        ];
        children.Add(FeUiStyle.CardTitleNode("界面与兼容").At(children.Count, 0));
        children.Add(CheckBoxRowNode(EnableConfirmationDialogEntry, "启用确认弹窗").At(children.Count, 0));
        children.Add(CheckBoxRowNode(EnablePackageLogisticEntry, "PackageLogistic兼容亚空间").At(children.Count, 0));
        children.Add(ButtonNode(MainWindow.GetSwitchMainPanelButtonLabel(),
            () => MainWindow.SwitchMainPanelFrom(MainWindow.GetCurrentMainPanelType()))
            .At(children.Count, 0)
            .OnBuilt(btn => {
                switchMainPanelButton = btn;
                RefreshSwitchMainPanelButtonLabel();
            }));
        BuildLayout(wnd, trans, Grid(rows: [Px(FeUiStyle.HeaderHeight), Fr(1f)], rowGap: FeUiStyle.Gap,
            children: [
                FeUiStyle.HeaderCard("设置", "FE.Settings.Summary").At(0, 0),
                ContentCard(rows: children.Select(_ => Px(48f)).ToArray(), children: children).At(1, 0),
            ]));
        FeUiStyle.ApplyTextTree(trans);
    }

    /// <summary>仅刷新正在显示的设置页。</summary>
    public static void UpdateUI() {
        if (settingsTab != null && settingsTab.gameObject.activeInHierarchy) {
            bool editable = CanEditThresholds;
            if (DownloadThresholdSlider != null) { DownloadThresholdSlider.Slider.interactable = editable; }
            if (UploadThresholdSlider != null) { UploadThresholdSlider.Slider.interactable = editable; }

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
    private static LayoutLeaf<RectTransform> ChoiceComboBoxNode(string labelKey, OptionEntry<string> option,
        string tooltipKey = null) =>
        Node((_, root) => {
            float cy = root.sizeDelta.y * 0.5f;
            var label = Ui.Text(root, 0f, cy, labelKey, FeUiStyle.BodyFontSize);
            float left = label.preferredWidth + 16f;
            float width = root.sizeDelta.x - left;
            if (!string.IsNullOrEmpty(tooltipKey)) {
                Ui.TipsButton(root, root.sizeDelta.x - 24f, cy, labelKey, tooltipKey);
                width -= 30f;
            }
            var combo = Ui.ComboBox(root, left, cy, FeUiStyle.BodyFontSize).WithSize(width, 0).BindOption(option);
            // 非滚动页展开下拉框时，由原版置顶整行。
            combo.GetComponent<UIComboBox>().parentSibling = true;
        }).Name("labeled-combo-node");

    private static LayoutLeaf<RectTransform> LabeledSliderNode(string titleKey, OptionEntry<float> option,
        string tooltipKey, Action<UiSlider> onBuilt) =>
        Node((_, root) => {
            float cy = root.sizeDelta.y * 0.5f;
            var label = Ui.Text(root, 0f, cy, titleKey, FeUiStyle.BodyFontSize);
            float left = label.preferredWidth + 16f;
            float width = root.sizeDelta.x - left;
            if (!string.IsNullOrEmpty(tooltipKey)) {
                Ui.TipsButton(root, root.sizeDelta.x - 24f, cy, titleKey, tooltipKey);
                width -= 30f;
            }
            var slider = Ui.Slider(root, left, cy, option, new StationThresholdMapper(), format: "P0", width: width);
            onBuilt?.Invoke(slider);
        }).Name("labeled-slider-node");

    private static LayoutLeaf<RectTransform> CheckBoxRowNode(OptionEntry<bool> option, string labelKey) =>
        Node((_, root) => {
            float cy = root.sizeDelta.y * 0.5f;
            Ui.CheckBox(root, 0f, cy, option, labelKey, fontSize: FeUiStyle.BodyFontSize);
        }).Name("checkbox-row-node");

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
