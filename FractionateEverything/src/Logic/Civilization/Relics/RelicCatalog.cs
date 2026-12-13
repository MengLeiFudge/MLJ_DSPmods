using System;
using System.Collections.Generic;
using System.Linq;

using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Relics;

internal enum RelicGroup {
    BirthSystem,
    RareStar,
    RareTheme,
}

/// <summary>纪念品的存档身份、联机序号及展示资源。</summary>
internal sealed class RelicDefinition(int index, string id, RelicGroup group, int iconItemId, string textKey) {
    internal int Index { get; } = index;
    internal string Id { get; } = id;
    internal RelicGroup Group { get; } = group;
    internal int IconItemId { get; } = iconItemId;
    internal string NameKey { get; } = textKey + ".Name";
    internal string ClueKey { get; } = textKey + ".Clue";
    internal string BackgroundKey { get; } = textKey + ".Background";
    internal string BonusKey { get; } = textKey + ".Bonus";
}

internal static class RelicCatalog {
    // 序号由联机动作 4 使用，存档使用字符串 ID。新增条目时保留已有身份。
    internal static IReadOnlyList<RelicDefinition> All { get; } = Array.AsReadOnly(new RelicDefinition[] {
        new(1, RelicBonuses.BirthHome, RelicGroup.BirthSystem, IFE残片, "FE.Relics.BirthHome"),
        new(2, RelicBonuses.BirthRock2, RelicGroup.BirthSystem, I处理器, "FE.Relics.BirthRock2"),
        new(3, RelicBonuses.BirthRock3, RelicGroup.BirthSystem, I蓄电器, "FE.Relics.BirthRock3"),
        new(4, RelicBonuses.StarBlackHole, RelicGroup.RareStar, I奇异物质, "FE.Relics.StarBlackHole"),
        new(5, RelicBonuses.StarNeutron, RelicGroup.RareStar, I超级磁场环, "FE.Relics.StarNeutron"),
        new(6, RelicBonuses.StarWhiteDwarf, RelicGroup.RareStar, I钛晶石, "FE.Relics.StarWhiteDwarf"),
        new(7, RelicBonuses.StarRedGiant, RelicGroup.RareStar, IFE丰碑结晶, "FE.Relics.StarRedGiant"),
        new(8, RelicBonuses.StarBlueGiant, RelicGroup.RareStar, I卡西米尔晶体, "FE.Relics.StarBlueGiant"),
        new(9, RelicBonuses.StarOType, RelicGroup.RareStar, I空间翘曲器, "FE.Relics.StarOType"),
        new(10, RelicBonuses.ThemeOcean, RelicGroup.RareTheme, I钛化玻璃, "FE.Relics.ThemeOcean"),
        new(11, RelicBonuses.ThemeLava, RelicGroup.RareTheme, I位面熔炉, "FE.Relics.ThemeLava"),
        new(12, RelicBonuses.ThemeIce, RelicGroup.RareTheme, I可燃冰, "FE.Relics.ThemeIce"),
    });

    private static readonly Dictionary<string, RelicDefinition> ById = All.ToDictionary(relic => relic.Id);

    internal static RelicDefinition Get(int index) => index >= 1 && index <= All.Count ? All[index - 1] : null;

    internal static bool Contains(string id) => ById.ContainsKey(id);
}
