using System;
using System.Reflection;
using BepInEx.Bootstrap;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization.Monument;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using static FE.Utils.Utils;

namespace FE.Compatibility.Mods;

/// <summary>
/// MoreMegaStructure 模组检测与软兼容集成：将分馏丰碑无缝并入其戴森球编辑器规划栏，并与 0~6 巨构互斥。
/// </summary>
public static class MoreMegaStructure {
    public const string GUID = "Gnimaerd.DSP.plugin.MoreMegaStructure";
    public static bool Enable;
    public static Assembly assembly;

    private static Type mmsType;
    private static Type uiReceiverType;
    private static FieldInfo starMegaTypeField;
    private static FieldInfo curStarField;
    private static FieldInfo setMegaGroupField;
    private static FieldInfo set2DysonButtonObjField;
    private static FieldInfo set2DysonButtonTextField;
    private static FieldInfo set2StarCannonButtonObjField;
    private static FieldInfo rightBarObjField;
    private static FieldInfo rightDysonTitleField;
    private static FieldInfo normalTextColorField;
    private static FieldInfo currentTextColorField;
    private static FieldInfo disableTextColorField;
    private static MethodInfo onMegaTypeChangedMethod;
    private static MethodInfo refreshUILabelsMethod;

    private static FieldInfo oriMode1ButtonObjField;
    private static FieldInfo oriMode2ButtonObjField;
    private static FieldInfo applyAllObj0Field;
    private static FieldInfo productSetParentObjField;

    private static GameObject monumentButtonObj;
    private static Text monumentButtonText;

    public static void Compatible() {
        Enable = Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo);
        if (!Enable || pluginInfo == null) {
            return;
        }
        assembly = pluginInfo.Instance.GetType().Assembly;
        mmsType = assembly.GetType("MoreMegaStructure.MoreMegaStructure");
        uiReceiverType = assembly.GetType("MoreMegaStructure.UIReceiverPatchers");
        if (mmsType == null) {
            CheckPlugins.LogWarning("MoreMegaStructure type not found; skipping soft UI integration.");
            return;
        }

        starMegaTypeField = AccessTools.Field(mmsType, "StarMegaStructureType");
        curStarField = AccessTools.Field(mmsType, "curStar");
        setMegaGroupField = AccessTools.Field(mmsType, "setMegaGroupObj");
        set2DysonButtonObjField = AccessTools.Field(mmsType, "set2DysonButtonObj");
        set2DysonButtonTextField = AccessTools.Field(mmsType, "set2DysonButtonTextTrans");
        set2StarCannonButtonObjField = AccessTools.Field(mmsType, "set2StarCannonButtonObj");
        rightBarObjField = AccessTools.Field(mmsType, "rightBarObj");
        rightDysonTitleField = AccessTools.Field(mmsType, "RightDysonTitle");
        normalTextColorField = AccessTools.Field(mmsType, "normalTextColor");
        currentTextColorField = AccessTools.Field(mmsType, "currentTextColor");
        disableTextColorField = AccessTools.Field(mmsType, "disableTextColor");
        onMegaTypeChangedMethod = AccessTools.Method(mmsType, "OnMegaTypeChanged");
        refreshUILabelsMethod = AccessTools.Method(mmsType, "RefreshUILabels", [typeof(StarData), typeof(bool)]);

        if (uiReceiverType != null) {
            oriMode1ButtonObjField = AccessTools.Field(uiReceiverType, "oriMode1ButtonObj");
            oriMode2ButtonObjField = AccessTools.Field(uiReceiverType, "oriMode2ButtonObj");
            applyAllObj0Field = AccessTools.Field(uiReceiverType, "applyAllObj0");
            productSetParentObjField = AccessTools.Field(uiReceiverType, "productSetParentObj");
        }

        var harmony = new Harmony(PluginInfo.PLUGIN_GUID + ".Compatibility.MoreMegaStructure");
        MethodInfo initMegaUi = AccessTools.Method(mmsType, "InitMegaSetUI");
        if (initMegaUi != null) {
            harmony.Patch(initMegaUi, postfix: new HarmonyMethod(typeof(MoreMegaStructure), nameof(InitMegaSetUI_Postfix)));
        }
        if (refreshUILabelsMethod != null) {
            harmony.Patch(refreshUILabelsMethod, postfix: new HarmonyMethod(typeof(MoreMegaStructure), nameof(RefreshUILabels_Postfix)));
        }
        MethodInfo setMega = AccessTools.Method(mmsType, "SetMegaStructure", [typeof(int)]);
        if (setMega != null) {
            harmony.Patch(setMega,
                prefix: new HarmonyMethod(typeof(MoreMegaStructure), nameof(SetMegaStructure_Prefix)),
                postfix: new HarmonyMethod(typeof(MoreMegaStructure), nameof(SetMegaStructure_Postfix)));
        }
        CheckPlugins.LogInfo("MoreMegaStructure Compat finish.");
    }

    /// <summary>规划为分馏丰碑时，将同一星系在更多巨构中的类型归零以保持互斥。</summary>
    internal static void ClearOtherMegaTypeForMonument(int starId) {
        if (!Enable || starId <= 0 || starMegaTypeField?.GetValue(null) is not int[] types) { return; }
        int idx = starId - 1;
        if (idx < 0 || idx >= types.Length || types[idx] == 0) { return; }
        types[idx] = 0;
        onMegaTypeChangedMethod?.Invoke(null, null);
    }

    /// <summary>刷新更多巨构的戴森球编辑器规划栏显示。</summary>
    internal static void RefreshDysonEditorUI(StarData star) {
        if (!Enable || star == null || refreshUILabelsMethod == null) { return; }
        try {
            refreshUILabelsMethod.Invoke(null, [star, false]);
        } catch (Exception ex) {
            CheckPlugins.LogWarning($"MoreMegaStructure RefreshUILabels failed: {ex.Message}");
        }
    }

    /// <summary>从物质解压器等星系切到分馏丰碑星系时，恢复射线接收站原版双模式与“应用到全部”按钮可见性。</summary>
    internal static void EnsureDefaultReceiverButtonsVisible() {
        if (!Enable || uiReceiverType == null) { return; }
        if (oriMode1ButtonObjField?.GetValue(null) is GameObject mode1 && !mode1.activeSelf) { mode1.SetActive(true); }
        if (oriMode2ButtonObjField?.GetValue(null) is GameObject mode2 && !mode2.activeSelf) { mode2.SetActive(true); }
        if (applyAllObj0Field?.GetValue(null) is GameObject applyAll && !applyAll.activeSelf) { applyAll.SetActive(true); }
        if (productSetParentObjField?.GetValue(null) is GameObject subGroup && subGroup.activeSelf) { subGroup.SetActive(false); }
    }

    private static void EnsureMonumentButton() {
        if (monumentButtonObj != null) { return; }
        if (setMegaGroupField?.GetValue(null) is not GameObject group
            || set2DysonButtonObjField?.GetValue(null) is not GameObject template) { return; }
        monumentButtonObj = UnityEngine.Object.Instantiate(template, group.transform, false);
        monumentButtonObj.name = "set-mega-fe-monument";
        monumentButtonObj.SetActive(true);
        monumentButtonObj.transform.localPosition = new Vector3(30f, -245f, 0f);
        monumentButtonObj.GetComponent<RectTransform>().sizeDelta = new Vector2(220f, 28f);
        monumentButtonText = monumentButtonObj.transform.Find("Text")?.GetComponent<Text>();
        Button button = monumentButtonObj.GetComponent<Button>();
        if (button != null) {
            button.interactable = true;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => {
                if (curStarField?.GetValue(null) is StarData star) {
                    MonumentNetwork.RequestMonumentStar(star.id, true);
                }
            });
        }
        UIButton uiButton = monumentButtonObj.GetComponent<UIButton>();
        if (uiButton != null) {
            uiButton.tips.tipTitle = "FE.Monument.EditorTipTitle".Translate();
            uiButton.tips.tipText = "FE.Monument.EditorTipBody".Translate();
            uiButton.tips.delay = 0.3f;
            uiButton.tips.width = 280;
            uiButton.tips.corner = 9;
        }
    }

    private static void InitMegaSetUI_Postfix() => EnsureMonumentButton();

    private static void RefreshUILabels_Postfix(StarData star) {
        if (star == null) { return; }
        EnsureMonumentButton();
        if (monumentButtonObj == null || monumentButtonText == null) { return; }

        bool starCannonVisible = set2StarCannonButtonObjField?.GetValue(null) is GameObject cannon && cannon.activeSelf;
        monumentButtonObj.transform.localPosition = new Vector3(30f, starCannonVisible ? -245f : -215f, 0f);
        if (rightBarObjField?.GetValue(null) is GameObject rightBar) {
            RectTransform rt = rightBar.GetComponent<RectTransform>();
            if (rt != null) {
                rt.sizeDelta = new Vector2(8f, starCannonVisible ? 273f : 243f);
            }
        }

        UIButton uiButton = monumentButtonObj.GetComponent<UIButton>();
        if (uiButton != null) {
            uiButton.tips.tipTitle = "FE.Monument.EditorTipTitle".Translate();
            uiButton.tips.tipText = "FE.Monument.EditorTipBody".Translate();
        }

        Color normalColor = normalTextColorField?.GetValue(null) is Color nc ? nc : Color.white;
        Color currentColor = currentTextColorField?.GetValue(null) is Color cc ? cc : new Color(1f, 0.75f, 0.1f, 1f);
        Color disableColor = disableTextColorField?.GetValue(null) is Color dc ? dc : new Color(0.75f, 0.75f, 0.75f, 1f);

        if (MonumentManager.IsMonumentStar(star.id)) {
            monumentButtonText.text = "当前".Translate() + " " + "FE.Monument.Title".Translate();
            monumentButtonText.color = currentColor;
            if (set2DysonButtonTextField?.GetValue(null) is Transform dysonTextTrans
                && dysonTextTrans.GetComponent<Text>() is Text dysonText) {
                dysonText.text = "规划".Translate() + "戴森球jinx".Translate();
                dysonText.color = normalColor;
            }
            if (rightDysonTitleField?.GetValue(null) is Text title) {
                title.text = "FE.Monument.Title".Translate() + " " + star.displayName;
            }
        } else {
            monumentButtonText.text = "规划".Translate() + "FE.Monument.Title".Translate();
            monumentButtonText.color = MonumentManager.IsMonumentUnlocked ? normalColor : disableColor;
        }
    }

    private static bool SetMegaStructure_Prefix(int type) {
        if (type != 0 || curStarField?.GetValue(null) is not StarData star || !MonumentManager.IsMonumentStar(star.id)) {
            return true;
        }
        // 星系当前在 FE 中为分馏丰碑且在更多巨构中为 0，点击“规划戴森球”时由 FE 处理切回普通戴森球。
        MonumentNetwork.RequestMonumentStar(star.id, false);
        return false;
    }

    private static void SetMegaStructure_Postfix(int type) {
        if (type == 0 || curStarField?.GetValue(null) is not StarData star) { return; }
        if (starMegaTypeField?.GetValue(null) is int[] types && star.id - 1 >= 0 && star.id - 1 < types.Length
            && types[star.id - 1] == type) {
            MonumentManager.ClearMonumentStarFromExternal(star.id);
        }
    }
}
