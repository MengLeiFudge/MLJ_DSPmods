using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Monument;

/// <summary>
/// 戴森球编辑器内的“分馏丰碑”星系规划入口：未安装更多巨构时提供原生风格独立按钮，已安装时复用更多巨构规划栏。
/// </summary>
internal static class MonumentEditorUI {
    private static readonly Color ActiveTextColor = new(1f, 0.78f, 0.25f, 1f);
    private static readonly Color NormalTextColor = new(1f, 1f, 1f, 0.9f);
    private static readonly Color DisabledTextColor = new(0.72f, 0.72f, 0.72f, 0.75f);

    private static GameObject toggleButtonObj;
    private static Text toggleButtonText;
    private static UIButton toggleUIButton;

    /// <summary>在星系规划状态变化后立即刷新当前打开的戴森球编辑器标题与按钮。</summary>
    internal static void RefreshCurrentEditor() {
        UIDysonEditor editor = UIRoot.instance?.uiGame?.dysonEditor;
        if (editor == null || !editor.active) { return; }
        StarData star = editor.selection?.viewStar ?? GameMain.localStar;
        if (star == null) { return; }
        if (MoreMegaStructure.Enable) {
            MoreMegaStructure.RefreshDysonEditorUI(star);
        } else {
            RefreshStandalone(editor, star);
        }
    }

    private static void EnsureStandaloneButton(UIDysonEditor editor) {
        if (MoreMegaStructure.Enable || toggleButtonObj != null) { return; }
        UIDEHierarchy hierarchy = editor?.controlPanel?.hierarchy;
        UIButton template = hierarchy?.layerPanel?.layerAddButton;
        if (hierarchy?.selfRect == null || template == null) { return; }

        toggleButtonObj = Object.Instantiate(template.gameObject, hierarchy.selfRect, false);
        toggleButtonObj.name = "fe-monument-star-toggle";
        toggleButtonObj.SetActive(true);

        RectTransform rt = toggleButtonObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(20f, 24f);
        rt.sizeDelta = new Vector2(220f, 30f);

        toggleButtonText = toggleButtonObj.transform.Find("Text")?.GetComponent<Text>();
        if (toggleButtonText != null) {
            toggleButtonText.material = null;
            toggleButtonText.fontSize = 14;
            toggleButtonText.alignment = TextAnchor.MiddleCenter;
        }

        Button button = toggleButtonObj.GetComponent<Button>();
        if (button != null) {
            button.interactable = true;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => {
                UIDysonEditor current = UIRoot.instance?.uiGame?.dysonEditor;
                StarData star = current?.selection?.viewStar ?? GameMain.localStar;
                if (star != null) {
                    MonumentNetwork.RequestMonumentStar(star.id, !MonumentManager.IsMonumentStar(star.id));
                }
            });
        }

        toggleUIButton = toggleButtonObj.GetComponent<UIButton>();
        if (toggleUIButton != null) {
            toggleUIButton.tips.delay = 0.3f;
            toggleUIButton.tips.width = 280;
            toggleUIButton.tips.corner = 9;
        }
    }

    private static void RefreshStandalone(UIDysonEditor editor, StarData star) {
        if (MoreMegaStructure.Enable || editor == null || star == null) { return; }
        EnsureStandaloneButton(editor);
        bool isMonument = MonumentManager.IsMonumentStar(star.id);
        bool unlocked = MonumentManager.IsMonumentUnlocked;
        if (toggleButtonObj != null) {
            toggleButtonObj.SetActive(unlocked || isMonument);
        }
        if (toggleButtonText != null) {
            toggleButtonText.text = (isMonument ? "FE.Monument.EditorActive" : "FE.Monument.EditorPlan").Translate();
            toggleButtonText.color = isMonument ? ActiveTextColor : (unlocked ? NormalTextColor : DisabledTextColor);
        }
        if (toggleUIButton != null) {
            toggleUIButton.tips.tipTitle = "FE.Monument.EditorTipTitle".Translate();
            toggleUIButton.tips.tipText = "FE.Monument.EditorTipBody".Translate();
        }
        Text overviewName = editor.controlPanel?.inspector?.overview?.nameText;
        if (overviewName != null) {
            overviewName.text = isMonument
                ? "FE.Monument.Title".Translate() + " " + star.displayName
                : "的戴森球".Translate() + star.displayName;
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIDysonEditor), nameof(UIDysonEditor._OnOpen))]
    private static void UIDysonEditor_OnOpen_Postfix(UIDysonEditor __instance) =>
        RefreshStandalone(__instance, __instance.selection?.viewStar ?? __instance.gameData?.localStar);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIDysonEditor), nameof(UIDysonEditor.OnViewStarChange))]
    private static void UIDysonEditor_OnViewStarChange_Postfix(UIDysonEditor __instance) =>
        RefreshStandalone(__instance, __instance.selection?.viewStar ?? __instance.gameData?.localStar);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIDysonEditor), nameof(UIDysonEditor.OnSelectionChange))]
    private static void UIDysonEditor_OnSelectionChange_Postfix(UIDysonEditor __instance) =>
        RefreshStandalone(__instance, __instance.selection?.viewStar ?? __instance.gameData?.localStar);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIDEOverview), nameof(UIDEOverview._OnInit))]
    private static void UIDEOverview_OnInit_Postfix(UIDEOverview __instance) {
        if (MoreMegaStructure.Enable || __instance?.dysonSphere?.starData == null || __instance.nameText == null) { return; }
        StarData star = __instance.dysonSphere.starData;
        if (MonumentManager.IsMonumentStar(star.id)) {
            __instance.nameText.text = "FE.Monument.Title".Translate() + " " + star.displayName;
        }
    }
}
