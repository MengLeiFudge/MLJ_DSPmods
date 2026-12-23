using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using DSPCore;
using FE.Compatibility.Nebula;
using FE.Lifecycle;
using FE.Logic.Civilization;
using FE.Logic.DataCenter;
using FE.UI.MainPanel.Theme;
using UnityEngine;
using UnityEngine.UI;
using static DSPCore.GridDsl;
using static FE.Configuration.ModSettings;
using static FE.Logic.Items.ItemManager;
using static FE.Logic.DataCenter.DataCenterInventory;
using static FE.Utils.Utils;

namespace FE.UI.MainPanel.ResourceInteraction;

/// <summary>
/// 亚空间物品上传、下载和筛选分页页面。
/// </summary>
public static class ItemInteraction {
    private const int RowCount = 8;
    private const int ColumnCount = 8;
    private const int ItemsPerPage = RowCount * ColumnCount;
    private const int FilterColumnCount = 4;
    private const float RefreshInterval = 0.15f;
    private static readonly (EItemType type, string labelKey)[] ItemTypeFilters = [
        (EItemType.Resource, "自然资源"),
        (EItemType.Material, "材料"),
        (EItemType.Component, "组件"),
        (EItemType.Product, "成品"),
        (EItemType.Logistics, "物流运输"),
        (EItemType.Production, "生产设备"),
        (EItemType.Decoration, "装饰物"),
        (EItemType.Turret, "武器"),
        (EItemType.Defense, "防御设施"),
        (EItemType.DarkFog, "黑雾物品"),
        (EItemType.Matrix, "科学矩阵"),
    ];
    private static readonly int[][] FractionateGroupItemIdGroups = [
        [IFE通用原胚],
        [IFE残片, IFE记忆源点, IFE实体元数据, IFE丰碑火箭, IFE丰碑结晶],
        [IFE基础矿物塔, IFE基础解析塔, IFE高级矿物塔, IFE高级交互塔, IFE高级转化塔],
        [IFE行星内物流交互站, IFE星际物流交互站],
        [I电磁矩阵, I能量矩阵, I结构矩阵, I信息矩阵, I引力矩阵, I宇宙矩阵],
    ];
    private static readonly HashSet<int> FractionateGroupItemIds =
        new(FractionateGroupItemIdGroups.SelectMany(group => group));

    private static RectTransform tab;

    private static ConfigEntry<int> SelectedFilterMaskEntry;
    private static int SelectedItemID;

    private static readonly UiImageButton[,] btnItems = new UiImageButton[RowCount, ColumnCount];
    private static readonly long?[,] renderedCounts = new long?[RowCount, ColumnCount];
    private static readonly UiCheckBox[] _typeFilterChecks = new UiCheckBox[ItemTypeFilters.Length];
    private static UiCheckBox _fractionateGroupCheckBox;
    private static UIButton _metadataExchangeButton;
    private static UIButton _searchButton;
    private static UIButton prevPageButton;
    private static UIButton nextPageButton;
    private static Text pageLabel;
    private static int currentPageIndex;
    private static int currentPageCount = 1;
    private static Text _capacityText;
    private static readonly UiImageButton[] expansionIcons = new UiImageButton[6];
    private static readonly Text[] expansionLabels = new Text[6];
    private static ItemProto[] sortedItems;
    private static ItemProto[] itemCatalog;
    private static readonly List<(ItemProto item, long count)> displayItems = [];
    private static float nextRefresh;
    private static readonly (int matrixId, bool active, int supplySeconds, double gain, double overflow, int language)?[]
        renderedExpansionTiers = new (int, bool, int, double, double, int)?[6];
    private static (int itemId, long count, long capacity, double scale, bool infinite, int language)? renderedCapacity;
    private static (int page, int total, int language)? renderedPage;
    private static bool ShowNotStoredItem => ShowNotStoredItemEntry.Value;

    public static void LoadConfig(ConfigFile configFile) {
        SelectedFilterMaskEntry = configFile.Bind("Item Interaction", "Selected Filter Mask", 0,
            "物品交互页面的类型筛选位掩码。");
        if (SelectedFilterMaskEntry.Value < 0) {
            SelectedFilterMaskEntry.Value = 0;
        }
    }

    public static void CreateUI(UiWindow wnd, RectTransform trans) {
        tab = trans;
        CreateUIInternal(wnd, trans);
        FeUiStyle.ApplyTextTree(trans);
        Array.Clear(renderedCounts, 0, renderedCounts.Length);
        nextRefresh = 0f;
        Array.Clear(renderedExpansionTiers, 0, renderedExpansionTiers.Length);
        renderedCapacity = null;
        renderedPage = null;
    }

    private static void CreateUIInternal(UiWindow wnd, RectTransform parent) {
        BuildLayout(wnd, parent,
            Grid(
                rows: [Px(FeUiStyle.HeaderHeight), Px(146f), Fr(1f), Px(FeUiStyle.FooterHeight)],
                rowGap: FeUiStyle.Gap,
                children: [
                    FeUiStyle.HeaderCard("亚空间仓储", "亚空间仓储摘要", "item-interaction-header").At(0, 0),
                    ContentCard(
                        strong: true,
                        rows: [Px(24f), Fr(1f)],
                        children: [
                            FeUiStyle.CardTitleNode("筛选条件", "item-interaction-filter-title").At(0, 0),
                            Grid(
                                rows: [Fr(1f), Fr(1f), Fr(1f), Fr(1f)],
                                cols: [Fr(1f), Fr(1f), Fr(1f), Fr(1f)],
                                rowGap: 4f,
                                columnGap: FeUiStyle.InnerGap,
                                children: BuildFilterNodes()).At(1, 0),
                        ]).At(1, 0).Name("item-interaction-filter-card"),
                    ContentCard(
                        rows: [Px(24f), Px(52f), Fr(1f)],
                        rowGap: 6f,
                        children: [
                            FeUiStyle.CardTitleNode("仓储物品", "item-interaction-grid-title").At(0, 0),
                            Grid(
                                cols: [Fr(1f), Px(330f), Px(28f), Px(28f)],
                                columnGap: 8f,
                                children: [
                                    TextNode("", fontSize: 13, color: FeUiStyle.ResolveColor(FeTextTone.Body), wrap: true)
                                        .At(0, 0).Name("item-interaction-grid-summary")
                                        .OnBuilt(text => {
                                            _capacityText = text;
                                            text.supportRichText = true;
                                        }),
                                    Grid(cols: [Fr(1f), Fr(1f), Fr(1f), Fr(1f), Fr(1f), Fr(1f)],
                                        children: BuildExpansionNodes()).At(0, 1),
                                    Node((_, cell) => Ui.TipsButton(cell, 0f, cell.sizeDelta.y * 0.5f,
                                        "FE.Storage.Expansion", "FE.Storage.ExpansionHelp"))
                                        .At(0, 2).Name("item-interaction-expansion-tip"),
                                    Node((_, cell) => Ui.TipsButton(cell, 0f, cell.sizeDelta.y * 0.5f,
                                        "提取物品", "提取物品说明"))
                                        .At(0, 3).Name("item-interaction-grid-tip"),
                                ]).At(1, 0),
                            Grid(
                                rows: BuildEqualRows(RowCount),
                                cols: BuildEqualRows(ColumnCount),
                                rowGap: 4f,
                                columnGap: 4f,
                                children: BuildItemGridNodes()).At(2, 0),
                        ]).At(2, 0).Name("item-interaction-grid-card"),
                    ContentCard(
                        children: [
                            Node((_, area) => BuildPagerBar(area)).At(0, 0).Name("item-interaction-pager"),
                        ]).At(3, 0).Name("item-interaction-footer-card"),
                ]));
    }

    private static void BuildPagerBar(RectTransform area) {
        float cy = area.sizeDelta.y * 0.5f;
        float width = area.sizeDelta.x;
        prevPageButton = Ui.Button(area, 0f, cy, "上一页", () => SetPage(currentPageIndex - 1),
            width: 120f, fontSize: 15, objectName: "item-interaction-prev-page");
        nextPageButton = Ui.Button(area, Math.Max(0f, width - 120f), cy, "下一页", () => SetPage(currentPageIndex + 1),
            width: 120f, fontSize: 15, objectName: "item-interaction-next-page");
        pageLabel = Ui.Text(area, Math.Max(0f, (width - 330f) * 0.5f), cy, "", 15, "item-interaction-page-label");
        pageLabel.rectTransform.sizeDelta = new Vector2(330f, 36f);
        pageLabel.alignment = TextAnchor.MiddleCenter;
        FeUiStyle.ApplyText(pageLabel, FeTextTone.Body);
    }

    private static void SetPage(int page) {
        int clamped = Math.Max(0, Math.Min(page, Math.Max(0, currentPageCount - 1)));
        if (clamped != currentPageIndex) {
            currentPageIndex = clamped;
            RefreshUI(force: true);
        }
    }

    /// <summary>每档固定一个图标与状态，供料变化不改变布局。</summary>
    private static IReadOnlyList<LayoutNode> BuildExpansionNodes() {
        var nodes = new List<LayoutNode>();
        for (int i = 0; i < expansionIcons.Length; i++) {
            int index = i;
            nodes.Add(Grid(rows: [Px(30f), Px(20f)], children: [
                Node((_, cell) => {
                    var button = Ui.ImageButton(cell, (cell.sizeDelta.x - 28f) * 0.5f, cell.sizeDelta.y * 0.5f,
                        LDB.items.Select(MainProgressMatrixIds[index]), 28f, 28f, objectName: $"expansion-matrix-{index}");
                    expansionIcons[index] = button;
                    button.UiButton.tips.type = UIButton.ItemTipType.Other;
                    button.UiButton.tips.itemId = 0;
                }).At(0, 0).Name($"expansion-matrix-{i}"),
                TextNode("", fontSize: 10, color: FeUiStyle.ResolveColor(FeTextTone.Body), anchor: TextAnchor.MiddleCenter)
                    .At(1, 0).Name($"expansion-state-{i}")
                    .OnBuilt(text => expansionLabels[index] = text),
            ]).At(0, i));
        }
        return nodes;
    }

    private static IReadOnlyList<LayoutNode> BuildFilterNodes() {
        var nodes = new List<LayoutNode> {
            Node((_, cell) => {
                Ui.CheckBox(cell, 0f, cell.sizeDelta.y * 0.5f, ShowNotStoredItemEntry, "显示未存储的物品",
                    _ => RefreshUI(force: true));
            }).At(0, 0).Span(1, 2).Name("item-interaction-show-empty"),
            ButtonNode("FE.Metadata.Exchange", () => {
                MetadataExchangeSync.Request();
                RefreshUI(force: true);
            }).At(0, 2).OnBuilt(button => {
                _metadataExchangeButton = button;
                button.BindTooltip(btn => {
                    btn.tips.tipTitle = "FE.Metadata.Exchange".Translate();
                    btn.tips.tipText = "FE.Metadata.ExchangeHelp".Translate();
                });
            }),
            ButtonNode("查找指定物品", SearchSpecifiedItem)
                .At(0, 3).Name("item-interaction-search")
                .OnBuilt(button => _searchButton = button),
        };

        for (int i = 0; i < ItemTypeFilters.Length; i++) {
            int row = i / FilterColumnCount;
            int col = i % FilterColumnCount;
            int filterIndex = i;
            string labelKey = ItemTypeFilters[i].labelKey;
            nodes.Add(Node((_, cell) => {
                var cb = Ui.CheckBox(cell, 0f, cell.sizeDelta.y * 0.5f, IsFilterSelected(filterIndex), labelKey, 14);
                _typeFilterChecks[filterIndex] = cb;
                cb.OnChecked += _ => {
                    SaveSelectedFilterMask();
                    currentPageIndex = 0;
                    RefreshUI(force: true);
                };
            }).At(row + 1, col).Name($"item-interaction-filter-{filterIndex}"));
        }

        nodes.Add(Node((_, cell) => {
            var cb = Ui.CheckBox(cell, 0f, cell.sizeDelta.y * 0.5f, IsFilterSelected(ItemTypeFilters.Length), "万物分馏", 14);
            _fractionateGroupCheckBox = cb;
            cb.OnChecked += _ => {
                SaveSelectedFilterMask();
                currentPageIndex = 0;
                RefreshUI(force: true);
            };
        }).At(3, 3).Name("item-interaction-filter-fractionate"));

        return nodes;
    }

    private static IReadOnlyList<LayoutTrack> BuildEqualRows(int count) {
        var rows = new List<LayoutTrack>(count);
        for (int i = 0; i < count; i++) {
            rows.Add(Fr(1f));
        }
        return rows;
    }

    private static IReadOnlyList<LayoutNode> BuildItemGridNodes() {
        var nodes = new List<LayoutNode>();
        for (int row = 0; row < RowCount; row++) {
            for (int col = 0; col < ColumnCount; col++) {
                int r = row;
                int c = col;
                nodes.Add(Node((_, cell) => {
                    var btn = Ui.ImageButton(cell, (cell.sizeDelta.x - 40f) * 0.5f, cell.sizeDelta.y * 0.5f,
                        null, 40f, 40f, objectName: $"item-interaction-item-{r}-{c}");
                    FeUiStyle.ApplyText(btn.CountText, FeTextTone.Accent, FeTextMaterialMode.VanillaGlow5x);
                    btn.OnClick += () => MoveItem(btn, true);
                    btn.OnRightClick += () => MoveItem(btn, false);
                    btn.WithDeselectOnHover(true);
                    btn.OnDeselect += () => SelectedItemID = 0;
                    btnItems[r, c] = btn;
                }).At(r, c).Name($"item-interaction-item-{r}-{c}"));
            }
        }
        return nodes;
    }

    private static void MoveItem(UiImageButton button, bool leftClick) {
        ClickToMoveModDataItem(button.ProtoID, leftClick);
        RefreshUI(force: true);
    }

    public static void UpdateUI() => RefreshUI(force: false);

    private static void RefreshUI(bool force) {
        if (tab == null || !tab.gameObject.activeInHierarchy) {
            return;
        }

        float now = Time.unscaledTime;
        int language = Localization.CurrentLanguageIndex;
        if (!force && now < nextRefresh && renderedPage?.language == language) { return; }
        nextRefresh = now + RefreshInterval;

        if (_metadataExchangeButton != null) {
            _metadataExchangeButton.button.interactable = GetModDataItemCount(IFE实体元数据) > 0;
        }

        List<(ItemProto item, long count)> items = GetDisplayItems();
        currentPageCount = Math.Max(1, (items.Count + ItemsPerPage - 1) / ItemsPerPage);
        currentPageIndex = Math.Max(0, Math.Min(currentPageIndex, currentPageCount - 1));
        int startIndex = currentPageIndex * ItemsPerPage;
        int endIndex = Math.Min(items.Count, startIndex + ItemsPerPage);

        int i = 0;
        int hoveredItemId = 0;
        for (int idx = startIndex; idx < endIndex; idx++) {
            (ItemProto item, long count) = items[idx];
            int row = i / ColumnCount;
            int col = i % ColumnCount;
            UiImageButton button = btnItems[row, col];
            button.gameObject.SetActive(true);
            if (!ReferenceEquals(button.Proto, item)) { button.Proto = item; }
            if (renderedCounts[row, col] != count) {
                renderedCounts[row, col] = count;
                button.CountText.text = count.FormatKMG();
                button.CountText.gameObject.SetActive(true);
            }
            bool selected = SelectedItemID > 0 && item.ID == SelectedItemID;
            if (button.Selected != selected) { button.Selected = selected; }
            if (button.UiButton.isPointerEnter) { hoveredItemId = item.ID; }
            i++;
        }
        for (; i < ItemsPerPage; i++) {
            int row = i / ColumnCount;
            int col = i % ColumnCount;
            btnItems[row, col].gameObject.SetActive(false);
        }

        UpdateSummary(hoveredItemId, language);
        if (prevPageButton != null) { prevPageButton.button.interactable = currentPageIndex > 0; }
        if (nextPageButton != null) { nextPageButton.button.interactable = currentPageIndex < currentPageCount - 1; }
        var page = (currentPageIndex, currentPageCount, language);
        if (pageLabel != null && renderedPage != page) {
            pageLabel.text = string.Format("第{0}页 / 共{1}页".Translate(), currentPageIndex + 1, currentPageCount);
        }
        renderedPage = page;
    }

    private static void UpdateSummary(int hoveredItemId, int language) {
        UpdateExpansionIcons(language);

        bool infinite = GrowthTechnologyManager.UltimateCapacity;
        double scale = infinite ? 0d : SubspaceExpansion.CapacityScale;
        long count = hoveredItemId > 0 ? GetModDataItemCount(hoveredItemId) : 0;
        long capacity = hoveredItemId > 0 && !infinite ? GetItemCapacity(hoveredItemId) : 0;
        var summary = (hoveredItemId, count, capacity, scale, infinite, language);
        if (renderedCapacity == summary) { return; }
        renderedCapacity = summary;

        double required = SubspaceExpansion.UltimateRequiredScale;
        string text;
        if (hoveredItemId > 0) {
            text = string.Format("FE.Storage.ItemCapacity".Translate(), LDB.items.Select(hoveredItemId)?.name ?? "?", count,
                infinite ? "∞" : capacity.ToString("N0"));
            text += "\n" + string.Format("FE.Storage.TotalMultiplier".Translate(), infinite ? "∞" : $"×{scale:0.00}");
        } else if (infinite) {
            text = "FE.Storage.CapacityInfinite".Translate();
        } else if (scale >= required) {
            text = string.Format("FE.Storage.CapacityReady".Translate(), scale);
        } else {
            text = string.Format("FE.Storage.CapacityProgress".Translate(), scale, required, scale / required);
        }
        _capacityText.text = text.WithColor(Gray);
    }

    private static void UpdateExpansionIcons(int language) {
        int activeMatrices = SubspaceExpansion.GetActiveMatrixMask();
        double overflow = Math.Round(SubspaceExpansion.OverflowGain, 2);
        var tiers = SubspaceExpansion.GetTierSnapshots();
        for (int i = 0; i < tiers.Length; i++) {
            var (matrixId, supplySeconds, gain) = tiers[i];
            bool active = (activeMatrices & (1 << i)) != 0;
            double displayedGain = Math.Round(gain, 2);
            var tier = (matrixId, active, supplySeconds, displayedGain, overflow, language);
            if (renderedExpansionTiers[i] == tier) { continue; }
            renderedExpansionTiers[i] = tier;

            UiImageButton icon = expansionIcons[i];
            icon.Selected = active;
            string status = active ? "FE.Storage.Active".Translate() : "FE.Storage.Standby".Translate();
            string label = active ? status : string.Empty;
            if (expansionLabels[i].text != label) { expansionLabels[i].text = label; }
            UIButton button = icon.UiButton;
            button.tips.tipTitle = LDB.items.Select(matrixId)?.name ?? "?";
            button.tips.tipText = string.Format("FE.Storage.ExpansionTierTip".Translate(), status, supplySeconds, displayedGain, overflow);
            button.UpdateTip();
        }
    }

    private static void SearchSpecifiedItem() {
        ClearAllGroupFilters();
        RefreshUI(force: true);

        var picker = UIRoot.instance?.uiGame?.itemPicker;
        if (picker == null || picker.active || _searchButton == null) { return; }
        var anchor = _searchButton;
        FeatureBootstrap.Mod.PickItem().Anchor(anchor).ShowLocked().OnSelected(item => {
            if (item == null || anchor == null || anchor != _searchButton || !anchor.gameObject.activeInHierarchy) { return; }
            if (GetModDataItemCount(item.ID) == 0) {
                ShowNotStoredItemEntry.Value = true;
            }
            SelectedItemID = item.ID;

            List<(ItemProto item, long count)> items = GetDisplayItems();
            int index = items.FindIndex(tuple => tuple.item.ID == item.ID);
            if (index >= 0) {
                currentPageIndex = index / ItemsPerPage;
            }
            RefreshUI(force: true);
        }).Open();
    }

    private static List<(ItemProto item, long count)> GetDisplayItems() {
        ItemProto[] catalog = LDB.items.dataArray;
        if (!ReferenceEquals(itemCatalog, catalog)) {
            sortedItems = catalog.OrderBy(item => itemValue[item.ID]).ToArray();
            itemCatalog = catalog;
        }
        displayItems.Clear();
        bool hasSelectedFilter = HasSelectedGroupFilter();
        bool showNotStored = ShowNotStoredItem;
        foreach (ItemProto item in sortedItems) {
            long count = GetModDataItemCount(item.ID);
            bool inFractionateGroup = FractionateGroupItemIds.Contains(item.ID);
            bool matchFractionateGroup = _fractionateGroupCheckBox != null
                                         && _fractionateGroupCheckBox.Checked
                                         && inFractionateGroup;

            if (!matchFractionateGroup && itemValue[item.ID] >= maxValue && count <= 0) {
                continue;
            }
            if (!ShouldDisplayItemByFilter(item, matchFractionateGroup, hasSelectedFilter)) {
                continue;
            }
            if (!matchFractionateGroup && count <= 0 && !showNotStored) {
                continue;
            }
            displayItems.Add((item, count));
        }
        return displayItems;
    }

    /// <summary>
    /// 当顶部有任意勾选时，仅显示命中的类型或“万物分馏”分组；全部取消勾选时回退到原来的全量列表。
    /// </summary>
    private static bool ShouldDisplayItemByFilter(ItemProto item, bool matchFractionateGroup, bool hasSelectedFilter) {
        if (!hasSelectedFilter) {
            return true;
        }

        if (matchFractionateGroup) {
            return true;
        }

        for (int i = 0; i < ItemTypeFilters.Length; i++) {
            if (_typeFilterChecks[i] != null
                && _typeFilterChecks[i].Checked
                && item.Type == ItemTypeFilters[i].type) {
                return true;
            }
        }
        return false;
    }

    private static bool HasSelectedGroupFilter() {
        if (_fractionateGroupCheckBox != null && _fractionateGroupCheckBox.Checked) {
            return true;
        }

        for (int i = 0; i < _typeFilterChecks.Length; i++) {
            if (_typeFilterChecks[i] != null && _typeFilterChecks[i].Checked) {
                return true;
            }
        }
        return false;
    }

    private static bool IsFilterSelected(int index) {
        int mask = SelectedFilterMaskEntry?.Value ?? 0;
        return (mask & (1 << index)) != 0;
    }

    private static void SaveSelectedFilterMask() {
        if (SelectedFilterMaskEntry == null) {
            return;
        }

        int mask = 0;
        for (int i = 0; i < _typeFilterChecks.Length; i++) {
            if (_typeFilterChecks[i] != null && _typeFilterChecks[i].Checked) {
                mask |= 1 << i;
            }
        }

        if (_fractionateGroupCheckBox != null && _fractionateGroupCheckBox.Checked) {
            mask |= 1 << ItemTypeFilters.Length;
        }

        SelectedFilterMaskEntry.Value = mask;
    }

    private static void ClearAllGroupFilters() {
        for (int i = 0; i < _typeFilterChecks.Length; i++) {
            if (_typeFilterChecks[i] != null) {
                _typeFilterChecks[i].Checked = false;
            }
        }

        if (_fractionateGroupCheckBox != null) {
            _fractionateGroupCheckBox.Checked = false;
        }
        SaveSelectedFilterMask();
        currentPageIndex = 0;
    }

    #region 模组存档接口实现

    public static void Import(BinaryReader r) {
        r.ReadBlocks();
    }

    public static void Export(BinaryWriter w) {
        w.WriteBlocks();
    }

    public static void IntoOtherSave() {
        SelectedItemID = 0;
        // 切档已释放窗口，直接清空筛选状态，避免访问旧窗口的 Unity 控件。
        tab = null;
        prevPageButton = null;
        nextPageButton = null;
        pageLabel = null;
        currentPageIndex = 0;
        currentPageCount = 1;
        _searchButton = null;
        if (SelectedFilterMaskEntry != null) { SelectedFilterMaskEntry.Value = 0; }
        _fractionateGroupCheckBox = null;
        Array.Clear(_typeFilterChecks, 0, _typeFilterChecks.Length);
        Array.Clear(btnItems, 0, btnItems.Length);
        nextRefresh = 0f;
        renderedCapacity = null;
        Array.Clear(renderedExpansionTiers, 0, renderedExpansionTiers.Length);
    }

    #endregion
}
