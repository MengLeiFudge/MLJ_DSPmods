using System;
using System.Collections.Generic;
using DSPCore;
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
    private const float DetailInnerLeft = 22f;
    private const float DetailInnerWidth = DetailWidth - DetailInnerLeft * 2;
    private readonly List<UiImageButton> detailIcons = [];
    private readonly List<RectTransform> filterButtons = [];
    private RectTransform root;
    private RectTransform scrollRoot;
    private Text summaryText;
    private Text actionText;
    private RectTransform actionButton;
    private RectTransform secondaryButton;
    private Text secondaryText;
    private UiCardBrowser<PageCard> browser;
    private int snapshotVersion;
    private PageCard SelectedCard => browser.SelectedIndex < 0 ? null : browser.List.Items[browser.SelectedIndex];
    private float nextRefresh;
    private int renderedFilter = -1;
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
    public void CreateUI(UiWindow window, RectTransform parent) {
        detailIcons.Clear();
        filterButtons.Clear();
        renderedFilter = -1;
        string previousSelectedKey = world == GameMain.data ? browser?.SelectedKey : null;
        root = FeUiStyle.CreateCard(parent, "card-browser", 0, 0, FeUiStyle.DesignWidth, FeUiStyle.DesignHeight,
            Color.clear, Color.clear);

        RectTransform header = FeUiStyle.CreateCard(root, "card-browser-header", 0, 0,
            FeUiStyle.DesignWidth, FeUiStyle.HeaderHeight, Color.clear, Color.clear);
        Text titleText = Ui.Text(header, 0f, 18f, Title, FeUiStyle.PageTitleFontSize, "header-title");
        FeUiStyle.ApplyText(titleText, FeTextTone.Title);
        summaryText = Ui.Text(header, 0f, 48f, Summary, 13, "header-summary");
        summaryText.rectTransform.sizeDelta = new Vector2(FeUiStyle.DesignWidth - Filters.Count * 150f, 24f);
        FeUiStyle.ApplyText(summaryText, FeTextTone.Body);

        for (int i = 0; i < Filters.Count; i++) {
            int index = i;
            RectTransform filterButton = AddButton(root, Filters[i].Translate(),
                FeUiStyle.DesignWidth - Filters.Count * 150 + i * 150, 0, 142, () => {
                    SelectedFilter = index;
                    browser.Refresh(Array.Empty<PageCard>());
                    nextRefresh = 0;
                    UpdateUI();
                });
            filterButtons.Add(filterButton);
        }

        browser = Ui.CardBrowser<PageCard>(root, 0f, 88f, FeUiStyle.DesignWidth, 679f,
            card => card.Key, BindList, BindDetail, options => {
                options.ObjectName = "card-browser-body";
                options.PageSize = PageSize;
                options.ListWidth = ListWidth;
                options.EmptyText = EmptyText;
            });
        // 翻页只换左侧槽位，同一份快照的详情无需重新排版。
        browser.VersionSelector = _ => snapshotVersion;
        browser.SelectionChanged += _ => SyncDetail(SelectedCard);

        RectTransform detail = browser.Detail.Root;
        browser.Detail.Title.fontSize = browser.Detail.Body.fontSize = 16;
        FeUiStyle.ApplyText(browser.Detail.Title, FeTextTone.Body);
        scrollRoot = (RectTransform)browser.Detail.Content.parent.parent;
        for (int i = 0; i < 10; i++) {
            var icon = Ui.ImageButton(detail, DetailInnerLeft + i * 46, 40, null);
            icon.UiButton.transitions = [];
            icon.SpriteImage.color = Color.white;
            icon.SpriteImage.preserveAspect = true;
            icon.gameObject.SetActive(false);
            detailIcons.Add(icon);
        }
        actionButton = AddButton(detail, "", DetailInnerLeft, 622, DetailInnerWidth, () => {
            SelectedCard?.Action?.Invoke();
            nextRefresh = 0;
        });
        actionButton.gameObject.SetActive(false);
        actionText = actionButton.GetComponentInChildren<UiFlatButton>(true).LabelText;
        secondaryButton = AddButton(detail, "", DetailInnerLeft + DetailInnerWidth - 370, 622, 370, () => {
            SelectedCard?.SecondaryAction?.Invoke();
            nextRefresh = 0;
        });
        secondaryButton.gameObject.SetActive(false);
        secondaryText = secondaryButton.GetComponentInChildren<UiFlatButton>(true).LabelText;
        nextRefresh = 0;
        UpdateUI();
        if (!string.IsNullOrEmpty(previousSelectedKey)) {
            browser.Select(previousSelectedKey);
            SyncDetail(SelectedCard);
        }
    }

    /// <summary>仅刷新可见页，每半秒读取一次领域快照。</summary>
    public void UpdateUI() {
        if (root == null || !root.gameObject.activeInHierarchy || Time.unscaledTime < nextRefresh) { return; }
        nextRefresh = Time.unscaledTime + 0.5f;
        if (world != GameMain.data) {
            world = GameMain.data;
            SelectedFilter = 0;
            browser.Refresh(Array.Empty<PageCard>());
        }
        if (renderedFilter != SelectedFilter) {
            for (int i = 0; i < filterButtons.Count; i++) {
                FeUiStyle.SetCardSelected(filterButtons[i], i == SelectedFilter);
            }
            renderedFilter = SelectedFilter;
        }
        var cards = ReadCards();
        summaryText.text = Summary;
        browser.EmptyText = EmptyText;
        snapshotVersion++;
        browser.Refresh(cards);
        SyncDetail(SelectedCard);
    }

    /// <summary>把条目写入列表槽位。</summary>
    /// <param name="index">完整列表下标。</param>
    /// <param name="card">条目数据。</param>
    /// <param name="slot">列表槽位。</param>
    private static void BindList(int index, PageCard card, UiPagedSlot slot) {
        slot.Title.text = card.Title;
        if (slot.Subtitle.gameObject.activeSelf) {
            // FE 使用可换行的标题和状态两行，复用槽位时只调整一次。
            slot.Subtitle.gameObject.SetActive(false);
            slot.Title.fontSize = 14;
            slot.Status.fontSize = 12;
            slot.Title.horizontalOverflow = slot.Status.horizontalOverflow = HorizontalWrapMode.Wrap;
            slot.Title.rectTransform.sizeDelta = new Vector2(188, 34);
            slot.Status.rectTransform.anchoredPosition = new Vector2(52, -37);
            slot.Status.rectTransform.sizeDelta = new Vector2(188, 22);
            slot.Icon.rectTransform.anchoredPosition = new Vector2(8, -12);
        }
        slot.Status.text = card.Status;
        slot.Status.color = card.Tint ?? FeUiStyle.ResolveColor(FeTextTone.Body);
        if (card.ShowIcon) {
            slot.SetIcon(LDB.items.Select(card.ItemId)?.iconSprite ?? LDB.items.Select(IFE残片)?.iconSprite, card.Tint);
        } else {
            slot.ClearIcon();
        }
        if (card.Progress >= 0) {
            slot.SetProgress(card.Progress, card.Tint ?? FeUiStyle.ProgressFillColor);
        } else {
            slot.HideProgress();
        }
    }

    /// <summary>把选中条目写入详情标题与正文。</summary>
    /// <param name="card">选中条目。</param>
    /// <param name="detail">详情控件。</param>
    private static void BindDetail(PageCard card, UiCardDetail detail) {
        detail.SetTitle(card.Title);
        detail.SetBody(card.Detail);
    }

    /// <summary>同步详情区图标、操作按钮与滚动高度。</summary>
    /// <param name="selected">当前选中条目；空态为空。</param>
    private void SyncDetail(PageCard selected) {
        int[] detailItems = selected?.DetailItems;
        int iconCount = detailItems?.Length ?? 0;
        for (int i = 0; i < detailIcons.Count; i++) {
            UiImageButton icon = detailIcons[i];
            bool visible = i < iconCount;
            if (icon.gameObject.activeSelf != visible) { icon.gameObject.SetActive(visible); }
            if (!visible) { continue; }
            int itemId = detailItems[i];
            // 悬停说明只在物品身份变化时更新，保留原版物品提示外观。
            if (icon.ProtoID != itemId) { icon.Proto = LDB.items.Select(itemId); }
        }
        bool hasSecondary = selected?.SecondaryAction != null;
        bool hasAction = selected?.Action != null || hasSecondary;
        bool showAction = selected?.Action != null;
        if (actionButton.gameObject.activeSelf != showAction) { actionButton.gameObject.SetActive(showAction); }
        if (secondaryButton.gameObject.activeSelf != hasSecondary) { secondaryButton.gameObject.SetActive(hasSecondary); }
        string actionLabel = selected?.ActionLabel ?? "";
        if (actionText.text != actionLabel) { actionText.text = actionLabel; }
        string secondaryLabel = selected?.SecondaryLabel ?? "";
        if (secondaryText.text != secondaryLabel) { secondaryText.text = secondaryLabel; }
        actionButton.sizeDelta = new Vector2(hasSecondary ? 370f : DetailInnerWidth, 36f);
        float top = iconCount > 0 ? 78f : 22f;
        float height = (hasAction ? 604f : 657f) - top;
        scrollRoot.anchoredPosition = new Vector2(DetailInnerLeft, -top);
        scrollRoot.sizeDelta = new Vector2(DetailInnerWidth, height);
        // Core 按整张卡片测量，图标与动作行占用的空间要从最小视口中扣除。
        var body = browser.Detail.Body.rectTransform;
        var content = browser.Detail.Content;
        float bodyBottom = body.sizeDelta.y - body.anchoredPosition.y;
        content.sizeDelta = new Vector2(content.sizeDelta.x, Mathf.Max(height, bodyBottom + 20f));
    }

    /// <summary>创建统一外观的明确操作按钮。</summary>
    /// <param name="parent">父节点。</param>
    /// <param name="label">按钮标题。</param>
    /// <param name="x">横向位置。</param>
    /// <param name="y">纵向位置。</param>
    /// <param name="width">按钮宽度。</param>
    /// <param name="action">点击动作。</param>
    /// <param name="height">按钮高度。</param>
    /// <returns>按钮所在的卡片。</returns>
    private static RectTransform AddButton(RectTransform parent, string label, float x, float y, float width,
        Action action, float height = 36f) {
        RectTransform card = FeUiStyle.CreateCard(parent, "action", x, y, width, height,
            FeUiStyle.CardBgColor, FeUiStyle.CardBorderColor);
        var button = Ui.FlatButton(card, 0, 0, label, action);
        FeUiStyle.NormalizeRectWithMargin(button, 0, 0, 0, 0);
        // 卡片负责圆角和选中描边，扁平按钮负责点击和文字。
        button.UiButton.transitions = [];
        Image fill = button.GetComponent<Image>() ?? button.gameObject.AddComponent<Image>();
        fill.color = Color.clear;
        fill.raycastTarget = true;
        button.UiButton.button.targetGraphic = card.GetComponent<Image>();
        button.UiButton.button.transition = Selectable.Transition.ColorTint;
        button.transform.Find("frame")?.gameObject.SetActive(false);
        Text text = button.LabelText ?? Ui.Text(button.RectTrans, 0, 0, label);
        FeUiStyle.NormalizeRectWithMargin(text, 0, 0, 0, 0);
        FeUiStyle.ApplyText(text);
        text.alignment = TextAnchor.MiddleCenter;
        text.supportRichText = true;
        text.raycastTarget = false;
        return card;
    }
}
