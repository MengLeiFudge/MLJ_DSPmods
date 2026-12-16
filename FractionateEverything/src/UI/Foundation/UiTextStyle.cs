using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace FE.UI.Foundation;

/// <summary>
/// UI 文字的语义色板。通过强类型枚举约束文字创建入口，防止直接传入不透明 <see cref="Color.white"/> 导致过曝。
/// </summary>
public enum UiTextTone {
    /// <summary>常规正文与按钮标签。</summary>
    Body,
    /// <summary>页标题与卡片标题。</summary>
    Title,
    /// <summary>空态、次要说明或弱化标签。</summary>
    Muted,
    /// <summary>蓝色高亮与数值计数。</summary>
    Accent,
    /// <summary>正向状态提示。</summary>
    Positive,
    /// <summary>警告、缺料或异常状态。</summary>
    Warning,
    /// <summary>金色强调状态。</summary>
    Gold,
}

/// <summary>
/// UI 文字材质模式。普通文字默认使用无倍增材质，显式微发光文字自动匹配原版 5x 校准色板。
/// </summary>
public enum UiTextMaterialMode {
    /// <summary>Unity 默认无倍增 UI 材质（material = null），物理杜绝 5x Bloom 过曝且支持 RectMask2D 裁剪。</summary>
    Default,
    /// <summary>原版 widget-text-alpha-5x（5 倍 HDR 亮度）材质，仅配合 0.59 标定色使用。</summary>
    VanillaGlow5x,
}

/// <summary>
/// 统一应用 UI 文字材质与校准颜色，避免普通文本误继承 5x 发光材质后被不透明颜色打爆 Bloom。
/// </summary>
public static class UiTextStyle {
    // DSPCore 的网格标签继承原版 5x 材质，标题和正文使用 FE 校准色，控件保留各自状态色。
    internal static void ApplyGrid(RectTransform root) {
        foreach (Text text in root.GetComponentsInChildren<Text>(true)) {
            if (text.color == UiStyle.Orange) { Apply(text, UiTextTone.Title); }
            else if (text.color == UiStyle.White || text.name == "label" || text.name == "button-text") { Apply(text); }
        }
    }

    // 默认无倍增材质色板（对应原版 54.4% 使用 material = null 的 UI 文本）。
    private static readonly Color DefaultBody = new(0xE0 / 255f, 0xE0 / 255f, 0xE0 / 255f, 0xEB / 255f);
    private static readonly Color DefaultTitle = new(0xFD / 255f, 0x96 / 255f, 0x5E / 255f, 0xF2 / 255f);
    private static readonly Color DefaultMuted = new(1f, 1f, 1f, 0.55f);
    private static readonly Color DefaultAccent = new(0x61 / 255f, 0xD8 / 255f, 1f, 0xEB / 255f);
    private static readonly Color DefaultPositive = new(0x60 / 255f, 0xC0 / 255f, 0f, 0xEB / 255f);
    private static readonly Color DefaultWarning = new(1f, 0x5D / 255f, 0x4C / 255f, 0xEB / 255f);
    private static readonly Color DefaultGold = new(0xE0 / 255f, 0xB0 / 255f, 0f, 0xEB / 255f);

    // 原版 widget-text-alpha-5x（_Multiplier = 5）标定色板，数值取自原版面板实测颜色。
    private static readonly Color GlowBody = new(0.59f, 0.59f, 0.59f, 1f);
    private static readonly Color GlowTitle = new(0.99f, 0.59f, 0.37f, 0.73f);
    private static readonly Color GlowMuted = new(0.59f, 0.59f, 0.59f, 0.71f);
    private static readonly Color GlowAccent = new(0.38f, 0.85f, 1f, 0.71f);
    private static readonly Color GlowPositive = new(0.35f, 0.72f, 0.25f, 0.75f);
    private static readonly Color GlowWarning = new(0.95f, 0.36f, 0.30f, 0.75f);
    private static readonly Color GlowGold = new(0.86f, 0.68f, 0.16f, 0.75f);

    /// <summary>
    /// 按材质模式解析对应语义色，确保 5x 材质永远不会收到未降亮的纯白或过曝颜色。
    /// </summary>
    public static Color ResolveColor(UiTextTone tone, UiTextMaterialMode materialMode = UiTextMaterialMode.Default) {
        if (materialMode == UiTextMaterialMode.VanillaGlow5x) {
            return tone switch {
                UiTextTone.Title => GlowTitle,
                UiTextTone.Muted => GlowMuted,
                UiTextTone.Accent => GlowAccent,
                UiTextTone.Positive => GlowPositive,
                UiTextTone.Warning => GlowWarning,
                UiTextTone.Gold => GlowGold,
                _ => GlowBody,
            };
        }
        return tone switch {
            UiTextTone.Title => DefaultTitle,
            UiTextTone.Muted => DefaultMuted,
            UiTextTone.Accent => DefaultAccent,
            UiTextTone.Positive => DefaultPositive,
            UiTextTone.Warning => DefaultWarning,
            UiTextTone.Gold => DefaultGold,
            _ => DefaultBody,
        };
    }

    /// <summary>
    /// 同时设置文字材质、语义颜色与裁剪支持，保证材质和色板严格成对匹配。
    /// </summary>
    public static void Apply(Text text, UiTextTone tone = UiTextTone.Body,
        UiTextMaterialMode materialMode = UiTextMaterialMode.Default) {
        if (text == null) {
            return;
        }
        text.material = materialMode == UiTextMaterialMode.VanillaGlow5x
            ? UIRoot.instance?.uiGame?.assemblerWindow?.stateText?.material
            : null;
        text.color = ResolveColor(tone, materialMode);
        text.maskable = true;
    }
}
