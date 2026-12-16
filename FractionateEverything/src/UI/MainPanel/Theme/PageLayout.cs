using DSPCore;
using FE.UI.Foundation;
using UnityEngine;
using UnityEngine.UI;
using static DSPCore.UiRectTransformUtils;

namespace FE.UI.MainPanel.Theme;

/// <summary>卡片详情专用的文字材质、进度条和无边框滚动区。</summary>
internal static class PageLayout {
    public static readonly Color ProgressTrackColor = new(1f, 1f, 1f, 0.10f);

    /// <summary>进度条主填充色。</summary>
    public static readonly Color ProgressFillColor = new(0.32f, 0.76f, 0.92f, 0.92f);

    /// <summary>滚动条轨道与滑块颜色。</summary>
    public static readonly Color ScrollbarTrackColor = new(1f, 1f, 1f, 0.08f);
    public static readonly Color ScrollbarHandleColor = new(0.72f, 0.82f, 0.88f, 0.62f);

    internal static Text AddCenteredText(RectTransform parent, string label, int fontSize, UiTextTone tone,
        TextAnchor anchor, float left, float top, float width, float height, string objectName, bool wrap = false) {
        Text text = UiPageLayout.AddCenteredText(parent, label, fontSize, UiTextStyle.ResolveColor(tone),
            anchor, left, top, width, height, objectName, wrap);
        UiTextStyle.Apply(text, tone);
        text.raycastTarget = false;
        return text;
    }

    /// <summary>
    /// 创建一条可动态更新的横向进度条，并返回填充图像。
    /// </summary>
    public static Image CreateProgressBar(RectTransform parent, string objectName, float left, float top,
        float width, float height, Color? fillColor = null) {
        var trackObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        RectTransform trackRect = trackObject.GetComponent<RectTransform>();
        NormalizeRectWithTopLeft(trackRect, left, top, parent);
        trackRect.sizeDelta = new Vector2(width, height);

        Image trackImage = trackObject.GetComponent<Image>();
        trackImage.sprite = parent.GetComponent<Image>().sprite;
        trackImage.type = Image.Type.Sliced;
        trackImage.color = ProgressTrackColor;
        trackImage.raycastTarget = false;

        var fillObject = new GameObject($"{objectName}-fill", typeof(RectTransform), typeof(Image));
        RectTransform fillRect = fillObject.GetComponent<RectTransform>();
        fillRect.SetParent(trackRect, false);
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        fillRect.localScale = Vector3.one;

        Image fillImage = fillObject.GetComponent<Image>();
        fillImage.sprite = trackImage.sprite;
        fillImage.type = Image.Type.Sliced;
        fillImage.color = fillColor ?? ProgressFillColor;
        fillImage.raycastTarget = false;
        return fillImage;
    }

    /// <summary>
    /// 更新进度条填充比例。
    /// </summary>
    public static void SetProgress(Image fillImage, float progress) {
        if (fillImage == null) {
            return;
        }
        RectTransform fillRect = fillImage.rectTransform;
        fillRect.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
    }

    /// <summary>
    /// 创建带裁剪、鼠标滚轮和自动隐藏右侧滚动条的无边框滚动区域。
    /// </summary>
    public static RectTransform CreateScrollableArea(RectTransform parent, string objectName, float left,
        float top, float width, float height, float contentHeight) {
        const float scrollbarWidth = 8f;
        const float scrollbarGap = 5f;

        var rootObject = new GameObject(objectName, typeof(RectTransform), typeof(ScrollRect));
        RectTransform root = rootObject.GetComponent<RectTransform>();
        NormalizeRectWithTopLeft(root, left, top, parent);
        root.sizeDelta = new Vector2(width, height);
        rootObject.AddComponent<UIScrollZone>();

        var viewportObject = new GameObject($"{objectName}-viewport",
            typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        RectTransform viewport = viewportObject.GetComponent<RectTransform>();
        viewport.SetParent(root, false);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = Vector2.zero;
        viewport.offsetMax = new Vector2(-(scrollbarWidth + scrollbarGap), 0f);
        viewport.localScale = Vector3.one;

        Image viewportImage = viewportObject.GetComponent<Image>();
        viewportImage.color = UiPageLayout.TransparentColor;
        viewportImage.raycastTarget = true;

        var contentObject = new GameObject($"{objectName}-content", typeof(RectTransform));
        RectTransform content = contentObject.GetComponent<RectTransform>();
        content.SetParent(viewport, false);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, Mathf.Max(contentHeight, height));
        content.localScale = Vector3.one;

        Scrollbar scrollbar = CreateVerticalScrollbar(root, $"{objectName}-scrollbar", scrollbarWidth, parent.GetComponent<Image>().sprite);
        ScrollRect scroll = rootObject.GetComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        scroll.verticalScrollbarSpacing = scrollbarGap;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 28f;
        scroll.inertia = true;
        scroll.decelerationRate = 0.135f;
        scroll.verticalNormalizedPosition = 1f;
        return content;
    }

    /// <summary>
    /// 将滚动区域恢复到顶部。
    /// </summary>
    public static void ScrollToTop(RectTransform contentRoot) {
        // CreateScrollableArea 返回 content，其两级父节点为滚动区根；隐藏时也必须复位。
        ScrollRect scroll = contentRoot?.parent?.parent?.GetComponent<ScrollRect>();
        if (scroll != null) {
            scroll.verticalNormalizedPosition = 1f;
        }
    }

    private static Scrollbar CreateVerticalScrollbar(RectTransform parent, string objectName, float width, Sprite sprite) {
        var scrollbarObject = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Scrollbar));
        RectTransform scrollbarRect = scrollbarObject.GetComponent<RectTransform>();
        scrollbarRect.SetParent(parent, false);
        scrollbarRect.anchorMin = new Vector2(1f, 0f);
        scrollbarRect.anchorMax = new Vector2(1f, 1f);
        scrollbarRect.pivot = new Vector2(1f, 0.5f);
        scrollbarRect.anchoredPosition = Vector2.zero;
        scrollbarRect.sizeDelta = new Vector2(width, 0f);
        scrollbarRect.localScale = Vector3.one;

        Image trackImage = scrollbarObject.GetComponent<Image>();
        trackImage.sprite = sprite;
        trackImage.type = Image.Type.Sliced;
        trackImage.color = ScrollbarTrackColor;

        var slidingObject = new GameObject("sliding-area", typeof(RectTransform));
        RectTransform slidingRect = slidingObject.GetComponent<RectTransform>();
        slidingRect.SetParent(scrollbarRect, false);
        slidingRect.anchorMin = Vector2.zero;
        slidingRect.anchorMax = Vector2.one;
        slidingRect.offsetMin = Vector2.one;
        slidingRect.offsetMax = -Vector2.one;
        slidingRect.localScale = Vector3.one;

        var handleObject = new GameObject("handle", typeof(RectTransform), typeof(Image));
        RectTransform handleRect = handleObject.GetComponent<RectTransform>();
        handleRect.SetParent(slidingRect, false);
        handleRect.anchorMin = Vector2.zero;
        handleRect.anchorMax = Vector2.one;
        handleRect.offsetMin = Vector2.zero;
        handleRect.offsetMax = Vector2.zero;
        handleRect.localScale = Vector3.one;

        Image handleImage = handleObject.GetComponent<Image>();
        handleImage.sprite = sprite;
        handleImage.type = Image.Type.Sliced;
        handleImage.color = ScrollbarHandleColor;

        Scrollbar scrollbar = scrollbarObject.GetComponent<Scrollbar>();
        scrollbar.handleRect = handleRect;
        scrollbar.targetGraphic = handleImage;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        return scrollbar;
    }
}
