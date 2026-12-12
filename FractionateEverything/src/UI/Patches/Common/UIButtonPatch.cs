using FE.Compatibility.Mods;
using HarmonyLib;
using UnityEngine;

namespace FE.UI.Patches.Common;

/// <summary>
/// 修正通用按钮提示弹窗层级的 UI 补丁。
/// </summary>
public static class UIButtonPatch {
    /// <summary>
    /// 在按钮提示弹窗创建或刷新时，将其所在容器置于同级最顶层，避免被自定义窗口遮挡。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIButtonTip), nameof(UIButtonTip.SetTip))]
    private static void UIButtonTip_SetTip_Postfix(UIButtonTip __instance) {
        if (UxAssist.Enable || __instance == null) {
            return;
        }
        Transform container = __instance.transform.parent?.parent;
        if (container != null && container.parent != null
            && container.GetSiblingIndex() != container.parent.childCount - 1) {
            container.SetAsLastSibling();
        }
    }
}
