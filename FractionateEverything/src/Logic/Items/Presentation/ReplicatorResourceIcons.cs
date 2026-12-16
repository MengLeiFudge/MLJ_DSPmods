using System.Runtime.CompilerServices;

using DSPCore;
using FE.Logic.Fractionation.Recipes;
using HarmonyLib;
using UnityEngine;

using static FE.FractionateEverything;

namespace FE.Logic.Items.Presentation;

/// <summary>为制造器分馏页补充非手搓资源图标，只提供物品提示，不向配方目录添加虚假制造来源。</summary>
internal static class ReplicatorResourceIcons {
    private static readonly ConditionalWeakTable<UIReplicatorWindow, UiImageButton[]> Views = new();

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(UIReplicatorWindow), nameof(UIReplicatorWindow.RefreshRecipeIcons))]
    private static void UIReplicatorWindow_RefreshRecipeIcons_Postfix(UIReplicatorWindow __instance) {
        UIReplicatorWindow window = __instance;
        bool visible = window.currentType == tab分馏;
        if (!visible && !Views.TryGetValue(window, out _)) { return; }
        UiImageButton[] icons = Views.GetValue(window, Create);
        for (int i = 0; i < icons.Length; i++) {
            ItemProto item = LDB.items.Select(FractionationTabLayout.ResourceItems[i]);
            bool show = visible && item != null && (window.isInstantItem || GameMain.history.ItemUnlocked(item.ID));
            icons[i].gameObject.SetActive(show);
            if (!show) { continue; }
            int row = item.GridIndex % 1000 / 100 - 1;
            int column = item.GridIndex % 100 - 1;
            icons[i].rectTrans.anchoredPosition = new Vector2(column * 46 + 3, -row * 46 - 3);
            icons[i].spriteImage.sprite = item.iconSprite;
        }
    }

    private static UiImageButton[] Create(UIReplicatorWindow window) {
        UiImageButton.InitBaseObject();
        int[] ids = FractionationTabLayout.ResourceItems;
        UiImageButton[] icons = new UiImageButton[ids.Length];
        for (int i = 0; i < ids.Length; i++) {
            var icon = UiImageButton.CreateImageButton(0, 0, (RectTransform)window.recipeBg.transform, null);
            icon.name = $"fe-resource-{ids[i]}";
            UIButton uiButton = icon.uiButton;
            uiButton.transitions = [];
            icon.spriteImage.color = Color.white;
            // 目录入口没有背包实物的数量与增产点；Other保留原型说明，省略实物增产区。
            uiButton.tips.type = UIButton.ItemTipType.Other;
            uiButton.tips.itemId = ids[i];
            uiButton.tips.delay = window.showTipsDelay;
            uiButton.tips.corner = window.tipAnchor;
            uiButton.UpdateTip();
            icons[i] = icon;
        }
        return icons;
    }
}
