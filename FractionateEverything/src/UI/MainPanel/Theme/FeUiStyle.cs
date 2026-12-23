using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace FE.UI.MainPanel.Theme;

/// <summary>FE 自定义页面的语义文字色板，与原版 HDR 亮度校准保持一致。</summary>
internal enum FeTextTone {
    Body,
    Title,
    Muted,
    Accent,
    Positive,
    Warning,
    Gold,
}

/// <summary>FE 文字材质模式：默认无倍增支持 RectMask2D，必要时匹配原版 5x HDR 发光材质。</summary>
internal enum FeTextMaterialMode {
    Default,
    VanillaGlow5x,
}

/// <summary>FE 主面板与扩展窗口的轻量布局、卡片外观与字体亮度校准工具。</summary>
internal static class FeUiStyle {
    internal const float DesignWidth = 1082f;
    internal const float DesignHeight = 767f;
    internal const float HeaderHeight = 72f;
    internal const float FooterHeight = 56f;
    internal const float Gap = 16f;
    internal const float InnerGap = 10f;
    internal const int PageTitleFontSize = 20;
    internal const int CardTitleFontSize = 16;
    internal const int BodyFontSize = 15;

    internal static readonly Color CardBgColor = new(0.11f, 0.14f, 0.19f, 0.72f);
    internal static readonly Color CardSelectedBgColor = new(0.18f, 0.27f, 0.36f, 0.88f);
    internal static readonly Color CardBorderColor = new(0.32f, 0.44f, 0.56f, 0.45f);
    internal static readonly Color CardSelectedBorderColor = new(0.45f, 0.76f, 0.98f, 0.85f);
    internal static readonly Color ProgressFillColor = new(0.35f, 0.72f, 0.95f, 0.92f);

    private static readonly Color DefaultBody = new(0xE0 / 255f, 0xE0 / 255f, 0xE0 / 255f, 0xEB / 255f);
    private static readonly Color DefaultTitle = new(0xFD / 255f, 0x96 / 255f, 0x5E / 255f, 0xF2 / 255f);
    private static readonly Color DefaultMuted = new(1f, 1f, 1f, 0.55f);
    private static readonly Color DefaultAccent = new(0x61 / 255f, 0xD8 / 255f, 1f, 0xEB / 255f);
    private static readonly Color DefaultPositive = new(0x60 / 255f, 0xC0 / 255f, 0f, 0xEB / 255f);
    private static readonly Color DefaultWarning = new(1f, 0x5D / 255f, 0x4C / 255f, 0xEB / 255f);
    private static readonly Color DefaultGold = new(0xE0 / 255f, 0xB0 / 255f, 0f, 0xEB / 255f);

    private static readonly Color GlowBody = new(0.59f, 0.59f, 0.59f, 1f);
    private static readonly Color GlowTitle = new(0.99f, 0.59f, 0.37f, 0.73f);
    private static readonly Color GlowMuted = new(0.59f, 0.59f, 0.59f, 0.71f);
    private static readonly Color GlowAccent = new(0.38f, 0.85f, 1f, 0.71f);
    private static readonly Color GlowPositive = new(0.35f, 0.72f, 0.25f, 0.75f);
    private static readonly Color GlowWarning = new(0.95f, 0.36f, 0.30f, 0.75f);
    private static readonly Color GlowGold = new(0.86f, 0.68f, 0.16f, 0.75f);

    internal static Color ResolveColor(FeTextTone tone, FeTextMaterialMode mode = FeTextMaterialMode.Default) {
        if (mode == FeTextMaterialMode.VanillaGlow5x) {
            return tone switch {
                FeTextTone.Title => GlowTitle,
                FeTextTone.Muted => GlowMuted,
                FeTextTone.Accent => GlowAccent,
                FeTextTone.Positive => GlowPositive,
                FeTextTone.Warning => GlowWarning,
                FeTextTone.Gold => GlowGold,
                _ => GlowBody,
            };
        }
        return tone switch {
            FeTextTone.Title => DefaultTitle,
            FeTextTone.Muted => DefaultMuted,
            FeTextTone.Accent => DefaultAccent,
            FeTextTone.Positive => DefaultPositive,
            FeTextTone.Warning => DefaultWarning,
            FeTextTone.Gold => DefaultGold,
            _ => DefaultBody,
        };
    }

    internal static void ApplyText(Text text, FeTextTone tone = FeTextTone.Body,
        FeTextMaterialMode mode = FeTextMaterialMode.Default) {
        if (text == null) { return; }
        text.material = mode == FeTextMaterialMode.VanillaGlow5x
            ? UIRoot.instance?.uiGame?.assemblerWindow?.stateText?.material
            : null;
        text.color = ResolveColor(tone, mode);
        text.maskable = true;
    }

    internal static void ApplyTextTree(RectTransform root, FeTextMaterialMode mode = FeTextMaterialMode.Default) {
        if (root == null) { return; }
        foreach (Text text in root.GetComponentsInChildren<Text>(true)) {
            if (text.color == DefaultTitle) { ApplyText(text, FeTextTone.Title, mode); }
            else if (text.color == DefaultMuted) { ApplyText(text, FeTextTone.Muted, mode); }
            else if (text.color == DefaultAccent) { ApplyText(text, FeTextTone.Accent, mode); }
            else if (text.name is "label" or "button-text" or "Text") { ApplyText(text, FeTextTone.Body, mode); }
        }
    }

    internal static RectTransform NormalizeRectWithTopLeft(Component cmp, float left, float top, Transform parent = null) {
        var rect = cmp.transform as RectTransform ?? cmp.GetComponent<RectTransform>();
        if (parent != null) { rect.SetParent(parent, false); }
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.localScale = Vector3.one;
        return rect;
    }

    internal static RectTransform NormalizeRectWithMargin(Component cmp, float top, float left, float bottom, float right,
        Transform parent = null) {
        var rect = cmp.transform as RectTransform ?? cmp.GetComponent<RectTransform>();
        if (parent != null) { rect.SetParent(parent, false); }
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
        rect.localScale = Vector3.one;
        return rect;
    }

    internal static RectTransform CreateCard(RectTransform parent, string name, float left, float top,
        float width, float height, Color? fillColor = null, Color? borderColor = null) {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        RectTransform rect = NormalizeRectWithTopLeft(go.transform, left, top, parent);
        rect.sizeDelta = new Vector2(width, height);
        Image bg = go.GetComponent<Image>();
        bg.color = fillColor ?? CardBgColor;
        bg.raycastTarget = true;
        if (borderColor.HasValue && borderColor.Value.a > 0f) {
            Outline outline = go.AddComponent<Outline>();
            outline.effectColor = borderColor.Value;
            outline.effectDistance = new Vector2(1f, -1f);
        }
        return rect;
    }

    internal static void SetCardSelected(RectTransform card, bool selected) {
        if (card == null) { return; }
        Image bg = card.GetComponent<Image>();
        if (bg != null) { bg.color = selected ? CardSelectedBgColor : CardBgColor; }
        Outline outline = card.GetComponent<Outline>();
        if (outline != null) { outline.effectColor = selected ? CardSelectedBorderColor : CardBorderColor; }
    }

    internal static LayoutGrid HeaderCard(string titleKey, string summaryKey, string objectName = "page-header") =>
        GridDsl.ContentCard(
            rows: [GridDsl.Px(26f), GridDsl.Fr(1f)],
            rowGap: 4f,
            children: [
                GridDsl.TextNode(titleKey, fontSize: PageTitleFontSize, color: ResolveColor(FeTextTone.Title),
                    anchor: TextAnchor.MiddleLeft).At(0, 0).Name(objectName + "-title"),
                GridDsl.TextNode(summaryKey, fontSize: 13, color: ResolveColor(FeTextTone.Muted),
                    anchor: TextAnchor.MiddleLeft, wrap: true).At(1, 0).Name(objectName + "-summary"),
            ]).Name(objectName);

    internal static LayoutLeaf<Text> CardTitleNode(string titleKey, string objectName = "card-title") =>
        GridDsl.TextNode(titleKey, fontSize: CardTitleFontSize, color: ResolveColor(FeTextTone.Title),
            anchor: TextAnchor.MiddleLeft).Name(objectName);
}
