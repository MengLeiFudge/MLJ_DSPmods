using System.Collections.Generic;

using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using FE.UI.MainPanel.Theme;

namespace FE.UI.MainPanel.Civilization;

/// <summary>浏览可选纪念品的环境线索、来源和永久被动加成。</summary>
public sealed class RelicCollectionPage : CardBrowserPage {
    private static readonly string[] CollectionFilters = ["FE.Relics.Uncollected", "FE.Relics.Collected"];

    protected override string Title => "遗物陈列".Translate();
    protected override string Summary => "FE.Relics.PageSummary".Translate();
    protected override IReadOnlyList<string> Filters => CollectionFilters;

    /// <inheritdoc />
    protected override IReadOnlyList<PageCard> ReadCards() {
        bool showCollected = SelectedFilter == 1;
        var cards = new List<PageCard>();
        foreach (RelicDefinition relic in RelicCatalog.All) {
            var entry = RelicManager.GetEntry(relic);
            if (entry.Collected != showCollected) { continue; }
            var card = new PageCard { Key = relic.Id, Title = relic.NameKey.Translate(), ItemId = relic.IconItemId };
            string bonus = relic.BonusKey.Translate();
            if (entry.Collected) {
                card.Status = entry.Planet?.displayName ?? "FE.Relics.Collected".Translate();
                string source = entry.Planet == null ? "FE.Relics.Unavailable".Translate()
                    : string.Format("FE.Relics.SourcePlanet".Translate(), entry.Planet.displayName);
                card.Detail = source + "\n\n" + relic.BackgroundKey.Translate() + "\n\n"
                    + string.Format("FE.Relics.ActiveBonus".Translate(), bonus);
            } else {
                string location = entry.Planet == null ? "FE.Relics.Unavailable".Translate()
                    : entry.CanTrack ? string.Format("FE.Relics.TargetPlanet".Translate(), entry.Planet.displayName)
                    : entry.HasSite ? "FE.Relics.LocationLocked".Translate() : "FE.Relics.LocationPending".Translate();
                card.Status = entry.Planet == null ? "FE.Relics.Unavailable".Translate()
                    : entry.Discovered ? "FE.Relics.Discovered".Translate() : "FE.Relics.Undiscovered".Translate();
                card.Detail = relic.ClueKey.Translate() + "\n\n" + location + "\n\n"
                    + string.Format("FE.Relics.BonusPreview".Translate(), bonus);
                if (entry.CanTrack) {
                    card.ActionLabel = (ExplorationDetector.IsTrackingRelic(relic) ? "取消标注" : "标注位置").Translate();
                    card.Action = () => ExplorationDetector.ToggleRelicTracking(relic);
                }
            }
            cards.Add(card);
        }
        return cards;
    }
}
