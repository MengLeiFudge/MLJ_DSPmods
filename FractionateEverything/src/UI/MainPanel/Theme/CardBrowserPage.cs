using System;
using System.Collections.Generic;
using FE.UI.Foundation;
using FE.UI.Foundation.Window;
using UnityEngine;
using UnityEngine.UI;
using static FE.Utils.Utils;

namespace FE.UI.MainPanel.Theme;

/// <summary>卡片浏览页的一项显示数据；操作由页面显式提供，不保存业务状态。</summary>
public sealed class PageCard {
    /// <summary>用于保持选择态的内部键，不直接显示。</summary>
    public string Key;
    /// <summary>卡片标题。</summary>
    public string Title;
    /// <summary>状态标签。</summary>
    public string Status;
    /// <summary>详情正文。</summary>
    public string Detail;
    /// <summary>物品图标身份，0使用未知图标。</summary>
    public int ItemId;
    /// <summary>0～1进度，负数表示不显示。</summary>
    public float Progress = -1;
    /// <summary>详情中的输入、输出物品图标。</summary>
    public int[] DetailItems = [];
    /// <summary>明确操作的按钮文案。</summary>
    public string ActionLabel;
    /// <summary>点击时调用领域命令或页面路由。</summary>
    public Action Action;
    /// <summary>可选的第二个领域操作；不提供时主操作仍占整行。</summary>
    public string SecondaryLabel;
    public Action SecondaryAction;
    /// <summary>可选状态色，同时用于图标、状态文字和进度条；为空时沿用默认外观。</summary>
    public Color? Tint;
    /// <summary>为 false 时不绘制列表图标，用于尚未发现、不能透露物品身份的占位项。</summary>
    public bool ShowIcon = true;
}

/// <summary>共享窄目录、分页与宽正文的页面骨架；每个业务页只提供展示数据。</summary>
public abstract class CardBrowserPage {
    private const int PageSize = 8;
    private const float ListWidth = 270f;
    private const float DetailWidth = 796f;
    private const float TipDelay = 0.4f;
    private const int TipCorner = 7;
    private static readonly Vector2 TipOffset = new(15f, -50f);
    private readonly List<(RectTransform Root, Text Title, Text Status, Image Icon, Image Progress, Image Border)> slots = [];
    private readonly List<DetailIcon> detailIcons = [];
    private RectTransform root;
    private RectTransform detailRoot;
    private RectTransform scrollRoot;
    /// <summary>独立标题使用字体样式加粗，避免依赖游戏不支持的加粗标签。</summary>
    private Text detailTitle;
    private Text detailText;
    private Text summaryText;
    private Text pagerText;
    private Text actionText;
    private Button actionButton;
    private Button secondaryButton;
    private Text secondaryText;
    private IReadOnlyList<PageCard> cards = Array.Empty<PageCard>();
    private string selectedKey;
    /// <summary>已排版的条目身份，仅在选择改变时重置阅读位置。</summary>
    private string renderedKey;
    /// <summary>已写入的详情文字与可见性，只在变化时重排。</summary>
    private string renderedTitleText;
    private string renderedBodyText;
    private bool renderedHasAction;
    private bool renderedHasSelection;
    private bool renderedHasSecondary;
    private bool renderedHasIcons;
    private int renderedDetailLanguage = -1;
    private int pageIndex;
    private float nextRefresh;
    private readonly List<Image> filterBorders = [];
    private GameData world;
    /// <summary>页内分类或状态索引，只影响展示。</summary>
    protected int SelectedFilter { get; private set; }
    /// <summary>页头切换项的翻译键；空集合表示不显示切换。</summary>
    protected virtual IReadOnlyList<string> Filters => Array.Empty<string>();

    /// <summary>页面标题。</summary>
    protected abstract string Title { get; }
    /// <summary>页头的一句叙事提示。</summary>
    protected abstract string Summary { get; }
    /// <summary>读取本页数据；业务状态仍归逻辑域。</summary>
    /// <returns>本页卡片列表。</returns>
    protected abstract IReadOnlyList<PageCard> ReadCards();
    /// <summary>没有任何条目时的叙事说明。</summary>
    protected virtual string EmptyText => "暂无记录。".Translate();

    /// <summary>按统一1082×767画布创建可点击卡片与滚动详情。</summary>
    /// <param name="window">当前外壳。</param>
    /// <param name="parent">页面父节点。</param>
    public void CreateUI(MyWindow window, RectTransform parent) {
        slots.Clear(); detailIcons.Clear(); filterBorders.Clear();
        renderedKey = renderedTitleText = renderedBodyText = null;
        renderedHasSecondary = false;
        renderedDetailLanguage = -1;
        root = PageLayout.CreateCard(parent, "card-browser", 0, 0, 1082, 767,
            PageLayout.TransparentColor, PageLayout.TransparentColor);
        var header = PageLayout.CreatePageHeader(window, root, Title, Summary);
        summaryText = header.Summary;
        for (int i = 0; i < Filters.Count; i++) {
            int index = i;
            Button filterButton = AddButton(root, Filters[i].Translate(), 1082 - Filters.Count * 150 + i * 150, 0, 142, () => {
                SelectedFilter = index;
                selectedKey = null;
                pageIndex = 0;
                nextRefresh = 0;
                UpdateUI();
            });
            filterBorders.Add(FindBorder((RectTransform)filterButton.transform));
        }
        RectTransform list = PageLayout.CreateContentCard(root, "cards", 0, 88, ListWidth, 679);
        RectTransform detail = PageLayout.CreateContentCard(root, "detail", ListWidth + 16, 88, DetailWidth, 679);
        for (int i = 0; i < PageSize; i++) {
            int slot = i;
            RectTransform card = PageLayout.CreateContentCard(list, $"entry-{i}", 10,
                10 + i * 75, ListWidth - 20, 69);
            Image icon = CreateIcon(card, 8, 12, 36);
            Text title = PageLayout.AddCenteredText(card, "", 14, UiTextTone.Body, TextAnchor.MiddleLeft, 52, 4, 188, 34, "title", true);
            Text status = PageLayout.AddCenteredText(card, "", 12, UiTextTone.Body, TextAnchor.MiddleLeft, 52, 37, 188, 24, "status", true);
            Image progress = PageLayout.CreateProgressBar(card, "progress", 8, 63, ListWidth - 36, 3);
            Button button = card.gameObject.AddComponent<Button>();
            card.GetComponent<Image>().raycastTarget = true;
            button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => {
                int index = pageIndex * PageSize + slot;
                if (index >= cards.Count) { return; }
                selectedKey = cards[index].Key;
                Render();
            });
            slots.Add((card, title, status, icon, progress, FindBorder(card)));
        }
        AddButton(list, "上一页", 10, 622, 80, () => { pageIndex = Math.Max(0, pageIndex - 1); Render(); });
        AddButton(list, "下一页", 180, 622, 80, () => { pageIndex = Math.Min(Math.Max(0, (cards.Count - 1) / PageSize), pageIndex + 1); Render(); });
        pagerText = PageLayout.AddCenteredText(list, "", 13, UiTextTone.Body, TextAnchor.MiddleCenter, 90, 622, 90, 36, "page-count");
        for (int i = 0; i < 10; i++) { detailIcons.Add(CreateTipIcon(detail, 22 + i * 46, 20, 40)); }
        detailRoot = PageLayout.CreateScrollableArea(detail, "description-scroll", 22, 22, DetailWidth - 44, 635, 635);
        scrollRoot = (RectTransform)detailRoot.parent.parent;
        detailTitle = PageLayout.AddCenteredText(detailRoot, "", 16, UiTextTone.Body, TextAnchor.UpperLeft, 0, 0, DetailWidth - 57, 24, "description-title", true);
        detailTitle.fontStyle = FontStyle.Bold;
        detailTitle.supportRichText = false;
        detailTitle.raycastTarget = false;
        detailTitle.resizeTextForBestFit = false;
        detailText = PageLayout.AddCenteredText(detailRoot, "", 16, UiTextTone.Body, TextAnchor.UpperLeft, 0, 0, DetailWidth - 57, 635, "description", true);
        detailText.raycastTarget = false;
        detailText.resizeTextForBestFit = false;
        actionButton = AddButton(detail, "", 22, 622, DetailWidth - 44, () => {
            foreach (PageCard card in cards) {
                if (card.Key == selectedKey) { card.Action?.Invoke(); break; }
            }
            nextRefresh = 0;
        });
        actionText = actionButton.GetComponentInChildren<Text>();
        secondaryButton = AddButton(detail, "", 404, 622, 370, () => {
            foreach (PageCard card in cards) {
                if (card.Key == selectedKey) { card.SecondaryAction?.Invoke(); break; }
            }
            nextRefresh = 0;
        });
        secondaryText = secondaryButton.GetComponentInChildren<Text>();
        nextRefresh = 0;
        UpdateUI();
    }

    /// <summary>仅刷新可见页，每半秒读取一次领域快照。</summary>
    public void UpdateUI() {
        if (root == null || !root.gameObject.activeInHierarchy || Time.unscaledTime < nextRefresh) { return; }
        nextRefresh = Time.unscaledTime + 0.5f;
        if (world != GameMain.data) {
            world = GameMain.data;
            SelectedFilter = 0;
            selectedKey = renderedKey = null;
            pageIndex = 0;
        }
        cards = ReadCards();
        summaryText.text = Summary;
        bool found = false;
        foreach (PageCard card in cards) { if (card.Key == selectedKey) { found = true; break; } }
        if (!found) {
            selectedKey = cards.Count > 0 ? cards[0].Key : null;
            pageIndex = 0;
        }
        pageIndex = Math.Min(pageIndex, Math.Max(0, (cards.Count - 1) / PageSize));
        Render();
    }

    /// <summary>重用现有卡片对象绘制列表及选中详情。</summary>
    private void Render() {
        for (int i = 0; i < filterBorders.Count; i++) {
            SetBorder(filterBorders[i], i == SelectedFilter);
        }
        PageCard selected = null;
        foreach (PageCard card in cards) { if (card.Key == selectedKey) { selected = card; break; } }
        for (int i = 0; i < slots.Count; i++) {
            var slot = slots[i];
            int index = pageIndex * PageSize + i;
            slot.Root.gameObject.SetActive(index < cards.Count);
            if (index >= cards.Count) { continue; }
            PageCard card = cards[index];
            slot.Title.text = card.Title;
            slot.Status.text = card.Status;
            slot.Icon.sprite = LDB.items.Select(card.ItemId)?.iconSprite ?? LDB.items.Select(IFE残片)?.iconSprite;
            slot.Icon.enabled = card.ShowIcon;
            slot.Icon.color = card.Tint ?? Color.white;
            slot.Status.color = card.Tint ?? White;
            slot.Progress.color = card.Tint ?? PageLayout.ProgressFillColor;
            slot.Progress.transform.parent.gameObject.SetActive(card.Progress >= 0);
            PageLayout.SetProgress(slot.Progress, card.Progress);
            SetBorder(slot.Border, card.Key == selectedKey);
        }
        pagerText.text = $"{pageIndex + 1} / {Math.Max(1, (cards.Count + PageSize - 1) / PageSize)}";
        // 游戏不解析加粗标签，标题使用独立 Text 的字体样式。
        int[] detailItems = selected?.DetailItems;
        int iconCount = detailItems?.Length ?? 0;
        bool hasSelection = selected != null;
        bool hasIcons = iconCount > 0;
        bool hasSecondary = selected?.SecondaryAction != null;
        bool hasAction = selected?.Action != null || hasSecondary;
        string title = selected?.Title ?? "";
        string body = hasSelection ? selected.Detail : EmptyText;
        // 文字、图标与操作只在内容或可见性变化时重排，避免每半秒触发首选高度排版。
        bool titleChanged = title != renderedTitleText;
        if (titleChanged) {
            renderedTitleText = title;
            detailTitle.text = title;
        }
        bool bodyChanged = body != renderedBodyText;
        if (bodyChanged) {
            renderedBodyText = body;
            detailText.text = body;
        }
        detailTitle.gameObject.SetActive(hasSelection);
        actionButton.gameObject.SetActive(selected?.Action != null);
        secondaryButton.gameObject.SetActive(hasSecondary);
        string actionLabel = selected?.ActionLabel ?? "";
        if (actionText.text != actionLabel) { actionText.text = actionLabel; }
        string secondaryLabel = selected?.SecondaryLabel ?? "";
        if (secondaryText.text != secondaryLabel) { secondaryText.text = secondaryLabel; }
        if (hasSecondary != renderedHasSecondary) {
            renderedHasSecondary = hasSecondary;
            float actionWidth = hasSecondary ? 370f : DetailWidth - 44;
            ((RectTransform)actionButton.transform).sizeDelta = new Vector2(actionWidth, 36);
            actionText.rectTransform.sizeDelta = new Vector2(actionWidth, 36);
        }
        int language = Localization.CurrentLanguageIndex;
        bool layoutChanged = titleChanged || bodyChanged || hasSelection != renderedHasSelection
            || hasAction != renderedHasAction || hasIcons != renderedHasIcons || language != renderedDetailLanguage;
        renderedHasAction = hasAction;
        renderedHasSelection = hasSelection;
        renderedHasIcons = hasIcons;
        renderedDetailLanguage = language;
        if (layoutChanged) {
            float top = hasIcons ? 78f : 22f;
            float detailHeight = (hasAction ? 604f : 657f) - top;
            float titleHeight = hasSelection ? Mathf.Ceil(detailTitle.preferredHeight) : 0f;
            float bodyTop = hasSelection ? titleHeight + 16f : 0f;
            float bodyHeight = Mathf.Ceil(detailText.preferredHeight);
            scrollRoot.anchoredPosition = new Vector2(22f, -top);
            scrollRoot.sizeDelta = new Vector2(DetailWidth - 44, detailHeight);
            detailTitle.rectTransform.sizeDelta = new Vector2(DetailWidth - 57, titleHeight);
            detailText.rectTransform.anchoredPosition = new Vector2(0f, -bodyTop);
            detailText.rectTransform.sizeDelta = new Vector2(DetailWidth - 57, bodyHeight);
            // 视口与滚动区同高，直接使用目标高度，避免读到上一帧的矩形。
            detailRoot.sizeDelta = new Vector2(detailRoot.sizeDelta.x,
                Mathf.Max(detailHeight, bodyTop + bodyHeight + 20f));
        }
        if (renderedKey != selectedKey) {
            PageLayout.ScrollToTop(detailRoot);
            renderedKey = selectedKey;
        }
        for (int i = 0; i < detailIcons.Count; i++) {
            DetailIcon icon = detailIcons[i];
            bool visible = i < iconCount;
            icon.Image.gameObject.SetActive(visible);
            if (!visible) { continue; }
            int itemId = detailItems[i];
            // 悬停说明只在物品身份变化时更新，保留原版物品提示外观。
            if (icon.ItemId != itemId) {
                icon.ItemId = itemId;
                icon.Image.sprite = LDB.items.Select(itemId)?.iconSprite;
                icon.Button.tips.itemId = itemId;
                icon.Button.UpdateTip();
            }
        }
    }

    /// <summary>详情物品图标及其原版悬停提示。</summary>
    private sealed class DetailIcon {
        public Image Image;
        public UIButton Button;
        public int ItemId;
    }

    /// <summary>缓存卡片描边图像，避免每次刷新按名字查找子节点。</summary>
    /// <param name="card">卡片根节点。</param>
    /// <returns>描边图像；缺失时为null。</returns>
    private static Image FindBorder(RectTransform card) {
        return card != null && card.Find("border") is Transform border ? border.GetComponent<Image>() : null;
    }

    /// <summary>按选中态写入已缓存的描边颜色。</summary>
    /// <param name="border">创建时缓存的描边图像。</param>
    /// <param name="selected">是否为选中态。</param>
    private static void SetBorder(Image border, bool selected) {
        if (border != null) {
            border.color = selected ? PageLayout.CardBorderColorSelected : PageLayout.CardBorderColor;
        }
    }

    /// <summary>创建带原版物品悬停说明的详情图标。</summary>
    /// <param name="parent">父节点。</param>
    /// <param name="x">横向位置。</param>
    /// <param name="y">纵向位置。</param>
    /// <param name="size">方形边长。</param>
    /// <returns>图标图像及其按钮。</returns>
    private static DetailIcon CreateTipIcon(RectTransform parent, float x, float y, float size) {
        var obj = new GameObject("item-icon", typeof(RectTransform), typeof(Image), typeof(Button), typeof(UIButton));
        var rect = obj.GetComponent<RectTransform>();
        RectTransformUtils.NormalizeRectWithTopLeft(rect, x, y, parent);
        rect.sizeDelta = new Vector2(size, size);
        var image = obj.GetComponent<Image>();
        image.preserveAspect = true;
        image.raycastTarget = true;
        var button = obj.GetComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        var uiButton = obj.GetComponent<UIButton>();
        // 原版 LateUpdate 直接遍历该数组；无过渡效果也必须提供空数组。
        uiButton.transitions = [];
        uiButton.Init();
        uiButton.tips.type = UIButton.ItemTipType.Item;
        uiButton.tips.itemId = 0;
        uiButton.tips.itemCount = 0;
        uiButton.tips.itemInc = 0;
        uiButton.tips.topLevel = true;
        uiButton.tips.delay = TipDelay;
        uiButton.tips.corner = TipCorner;
        uiButton.tips.offset = TipOffset;
        obj.SetActive(false);
        return new DetailIcon { Image = image, Button = uiButton, ItemId = -1 };
    }

    /// <summary>创建不参与点击拦截的物品图标。</summary>
    /// <param name="parent">父节点。</param>
    /// <param name="x">横向位置。</param>
    /// <param name="y">纵向位置。</param>
    /// <param name="size">方形边长。</param>
    /// <returns>图标组件。</returns>
    private static Image CreateIcon(RectTransform parent, float x, float y, float size) {
        var obj = new GameObject("item-icon", typeof(RectTransform), typeof(Image));
        var rect = obj.GetComponent<RectTransform>();
        RectTransformUtils.NormalizeRectWithTopLeft(rect, x, y, parent);
        rect.sizeDelta = new Vector2(size, size);
        var image = obj.GetComponent<Image>(); image.preserveAspect = true; image.raycastTarget = false;
        return image;
    }

    /// <summary>创建统一外观的明确操作按钮。</summary>
    /// <param name="parent">父节点。</param>
    /// <param name="label">按钮标题。</param>
    /// <param name="x">横向位置。</param>
    /// <param name="y">纵向位置。</param>
    /// <param name="width">按钮宽度。</param>
    /// <param name="action">点击动作。</param>
    /// <returns>按钮组件。</returns>
    private static Button AddButton(RectTransform parent, string label, float x, float y, float width, Action action) {
        RectTransform rect = PageLayout.CreateContentCard(parent, "action", x, y, width, 36);
        Image image = rect.GetComponent<Image>(); image.raycastTarget = true;
        Button button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        button.onClick.AddListener(() => action());
        PageLayout.AddCenteredText(rect, label, 14, UiTextTone.Body, TextAnchor.MiddleCenter, 0, 0, width, 36, "label").raycastTarget = false;
        return button;
    }
}
