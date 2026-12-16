using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DSPCore;
using FE.Compatibility.Mods;
using FE.Logic.Civilization.Relics;
using FE.Logic.Enhancements.Stacking;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>
/// 定义 FE 科技行，并把已完成等级投影到运行规则。
/// </summary>
public static class GrowthTechnologyManager {
    private static int mineralTraitLevel;
    private static int interactionTraitLevel;
    private static int conversionTraitLevel;
    private static volatile bool ultimateCapacity;
    private static volatile bool relicSurvey;
    private static volatile bool directedAnalysis;
    private static volatile bool hibernationProtection;
    private static volatile bool monumentCompleted;
    private static double subspaceEnergyRatio = 1d;
    private static volatile float mineralOutputRatio = 1f;

    /// <summary>一条成长科技行共享的显示与布局定义。</summary>
    private sealed class GrowthTechSeries(string nameKey, string descriptionKey, string iconPath, int row) {
        public readonly string NameKey = nameKey;
        public readonly string DescriptionKey = descriptionKey;
        public readonly string IconPath = iconPath;
        public readonly int Row = row;
    }

    /// <summary>单个科技原型承载的等级区间与线性成本增量。</summary>
    private readonly struct GrowthTechLevel(int level, int maxLevel, int linearCostIncrement = 0) {
        public readonly int Level = level;
        public readonly int MaxLevel = maxLevel;
        public readonly int LinearCostIncrement = linearCostIncrement;
    }

    /// <summary>行星亚空间交互科技方向的稳定内容 ID。</summary>
    public const string PlanetaryInteractionTechnologyContentId = "technology:planetary-subspace-interaction";

    /// <summary>星际亚空间交互科技方向的稳定内容 ID。</summary>
    public const string InterstellarInteractionTechnologyContentId = "technology:interstellar-subspace-interaction";

    /// <summary>超级压缩技术方向的稳定内容 ID。</summary>
    public const string StackTechnologyContentId = "technology:super-compression";

    /// <summary>亚空间存取能效科技方向的稳定内容 ID。</summary>
    public const string SubspaceEfficiencyTechnologyContentId = "technology:subspace-efficiency";

    internal const int FiniteGrowthLevelCount = 6;
    /// <summary>成长首行相对第二页宇宙探索的网格行，护盾链下方留出一行空白。</summary>
    private const int FirstGrowthRow = 36;

    /// <summary>六阶段成长的单种材料预算；实际材料及比例读取最终科技树。</summary>
    private static readonly int[] FiniteGrowthCosts = [200, 400, 800, 1200, 1600, 50000];
    private static readonly int[] StackCosts = [3000, 6000, 4000, 6000, 8000];
    private static readonly int[] StackStages = [3, 3, 4, 4, 4];
    private static readonly TechProto[] StackTechs = new TechProto[6];
    /// <summary>成长节点的阶段身份与预算，不受参考科技材料组合影响。</summary>
    private static readonly Dictionary<int, (int Stage, int Budget, int Increment)> ResearchCosts = [];
    /// <summary>成长节点相对成长首行的行列，最终加载后统一应用。</summary>
    private static readonly Dictionary<int, (int Row, int Column)> GrowthTechPositions = [];

    /// <summary>长链任务是否已授予无限仓储（热路径读取已同步缓存）。</summary>
    public static bool UltimateCapacity => ultimateCapacity;

    /// <summary>一次性能力由对应任务直接授予，运行效果读取已同步原版科技状态缓存。</summary>
    public static bool RelicSurvey => relicSurvey;
    public static bool DirectedAnalysis => directedAnalysis;
    public static bool HibernationProtection => hibernationProtection;
    public static bool MonumentCompleted => monumentCompleted;
    public static bool IsTaskTechnology(int id) => id is >= TFE遗迹测绘 and <= TFE丰碑通关;

    /// <summary>一次性研究完成后的剩余耗电倍率，索引零表示未研究。</summary>
    private static readonly double[] SubspaceEnergyRatios = [1d, 0.7d, 0.45d, 0.3d, 0.2d];

    /// <summary>交互站充电与储能倍率缓存；科技状态仍由原版历史拥有。</summary>
    public static double InteractionStationPowerRatio { get; private set; } = 1d;

    /// <summary>物流交互站实际采用的单件存取耗电倍率，绿矩阵封顶。</summary>
    public static double SubspaceEnergyRatio => Volatile.Read(ref subspaceEnergyRatio) * RelicBonuses.SubspaceEnergyMultiplier;

    /// <summary>获取高级矿物塔特质科技等级，范围 0..6。</summary>
    public static int AdvancedMineralTraitLevel => Volatile.Read(ref mineralTraitLevel);

    /// <summary>繁育成功轮的平均原胚产量，运行结算与界面共用。</summary>
    public static float EmbryoBreedingOutput => GetBreedingOutput(AdvancedInteractionTraitLevel, true);

    internal static float GetBreedingOutput(int level, bool includeRelics) =>
        1.5f + 0.25f * level + (includeRelics ? RelicBonuses.EmbryoBreedingBonus : 0f);

    /// <summary>原版矿物利用的采矿速度转为矿物成功轮产量倍率，不改变原料消耗。</summary>
    public static float MineralOutputRatio => mineralOutputRatio;

    /// <summary>高级矿物特质提供有限的额外产量倍率，与原版矿物利用相乘。</summary>
    public static float AdvancedMineralOutputRatio =>
        GetMineralTraitRatio(AdvancedMineralTraitLevel, true);

    internal static float GetMineralTraitRatio(int level, bool includeRelics) =>
        (1f + level * 0.25f) * (includeRelics ? RelicBonuses.AdvancedMineralOutputMultiplier : 1f);

    /// <summary>高级转化配方的材料回收比例，结算与科技汇总共用。</summary>
    public static float AdvancedConversionRecoveryRatio =>
        GetRecoveryRatio(AdvancedConversionTraitLevel, true);

    internal static float GetRecoveryRatio(int level, bool includeRelics) =>
        FE.Logic.Fractionation.Recipes.ConversionSpec.RecoveryRatio(level) + (includeRelics ? RelicBonuses.ConversionRecoveryBonus : 0f);

    /// <summary>获取高级交互塔特质科技等级，范围 0..6。</summary>
    public static int AdvancedInteractionTraitLevel => Volatile.Read(ref interactionTraitLevel);

    /// <summary>获取高级转化塔特质科技等级，范围 0..6。</summary>
    public static int AdvancedConversionTraitLevel => Volatile.Read(ref conversionTraitLevel);

    /// <summary>堆叠节点已按静态表完成一次配置；后续外部改表由 FinalizeResearchCosts 重算。</summary>
    private static bool stackProgressionConfigured;

    /// <summary>配置紫糖两级与绿糖三级堆叠，五个稳定身份连续排列。</summary>
    public static void ConfigureStackProgression() {
        if (stackProgressionConfigured && StackTechs[1] != null && StackTechs[5] != null) { return; }
        for (int level = 1; level <= 5; level++) {
            TechProto tech = StackTechs[level] ?? LDB.techs.Select(TFE分馏堆叠成长 + level);
            if (tech == null) { continue; }
            int stage = StackStages[level - 1];
            int budget = StackCosts[level - 1];
            int increment = 0;
            tech.Level = level;
            tech.MaxLevel = tech.Level;
            tech.PreTechs = level == 1 ? [] : [TFE分馏堆叠成长 + level - 1];
            ResearchCosts[tech.ID] = (stage, budget, increment);
            MatrixResearchCosts.Apply(tech, stage, budget, increment, includePrerequisites: false);
            ApplyGrowthPrerequisites(tech);
            GrowthTechPositions[tech.ID] = (3, level - 1);
            tech.Position = GetGrowthTechPosition(3, level - 1);
            tech.IsHiddenTech = true;
            tech.IsObsolete = false;
        }
        stackProgressionConfigured = true;
        RefreshStackTechLinks();
    }

    /// <summary>
    /// 判断科技节点是否属于当前存档实际使用的路线。
    /// </summary>
    public static bool IsTechnologyNodeActive(int techId) => LDB.techs.Select(techId)?.IsObsolete == false;

    /// <summary>
    /// 获取科技节点对应的解析内容 ID。
    /// </summary>
    public static bool TryGetTechnologyContentId(int techId, out string contentId) {
        contentId = techId switch {
            TFE遗迹测绘 => "task:survey",
            TFE定向解析 => "task:analysis",
            TFE休眠保护 => "task:hibernation",
            TFE丰碑通关 => "task:monument",
            TFE终极仓储 => "ultimate:capacity",
            TFE行星内物流交互 => PlanetaryInteractionTechnologyContentId,
            TFE星际物流交互 => InterstellarInteractionTechnologyContentId,
            > TFE分馏堆叠成长 and <= TFE分馏堆叠成长 + 5 => StackTechnologyContentId,
            > TFE亚空间能效 + 1 and <= TFE亚空间能效 + 5 =>
                SubspaceEfficiencyTechnologyContentId,
            > TFE交互站电力 and <= TFE交互站电力 + 5 => SubspaceEfficiencyTechnologyContentId,
            > TFE高级矿物特质 and <= TFE高级矿物特质 + FiniteGrowthLevelCount =>
                ResearchManager.AdvancedMineralTraitId,
            > TFE高级交互特质 and <= TFE高级交互特质 + FiniteGrowthLevelCount =>
                ResearchManager.AdvancedInteractionTraitId,
            > TFE高级转化特质 and <= TFE高级转化特质 + FiniteGrowthLevelCount =>
                ResearchManager.AdvancedConversionTraitId,
            _ => null,
        };
        return contentId != null;
    }

    /// <summary>
    /// 判断科技是否已经完成探索和解析，且可以公开真实内容或加入研究队列。
    /// </summary>
    public static bool IsTechnologyDiscovered(int techId) {
        if (IsTaskTechnology(techId)) {
            return ResearchManager.CurrentMatrixStage >= AbilityTasks.GetStage(techId) || GameMain.history?.TechUnlocked(techId) == true;
        }
        // 内容判断是纯 switch，先排除非 FE 节点，避免原型查表。
        if (!TryGetTechnologyContentId(techId, out string contentId) || !IsTechnologyNodeActive(techId)) {
            return false;
        }
        if (techId is TFE行星内物流交互 or TFE星际物流交互) {
            return ResearchManager.IsContentUnlocked(contentId);
        }
        int stage = GetResearchStage(techId);
        bool recovered = stage > 0 && ResearchManager.IsContentUnlocked(ResearchManager.StageContentId(stage));
        bool trait = contentId is ResearchManager.AdvancedMineralTraitId
            or ResearchManager.AdvancedInteractionTraitId or ResearchManager.AdvancedConversionTraitId;
        return recovered && (!trait || ResearchManager.IsContentUnlocked(contentId));
    }

    /// <summary>预告当前资格下的直接后继；只表示仍有未恢复内容，不授予研究资格。</summary>
    /// <param name="techId">活动FE科技的稳定ID。</param>
    /// <returns>满足原版物流资格或当前矩阵阶段及全部前置、但尚未恢复的节点为true。</returns>
    public static bool IsTechnologyPreview(int techId) {
        GameHistoryData history = GameMain.history;
        if (history == null || !TryGetTechnologyContentId(techId, out string contentId)
            || !IsTechnologyNodeActive(techId) || IsTaskTechnology(techId) || history.TechUnlocked(techId)
            || IsTechnologyDiscovered(techId)) {
            return false;
        }
        if (techId is TFE行星内物流交互 or TFE星际物流交互) {
            return history.TechUnlocked(techId == TFE行星内物流交互 ? T行星物流系统 : T星际物流系统);
        }
        TechProto tech = LDB.techs.Select(techId);
        int stage = GetResearchStage(techId);
        return stage > 0 && stage <= ResearchManager.CurrentMatrixStage
            && AreAllUnlocked(tech.PreTechs, history) && AreAllUnlocked(tech.PreTechsImplicit, history);
    }

    /// <summary>逐个核对前置科技是否已完成，避免界面刷新时分配委托。</summary>
    /// <param name="techIds">显式或隐式前置身份。</param>
    /// <param name="history">当前存档历史。</param>
    /// <returns>全部完成或没有前置时为true。</returns>
    private static bool AreAllUnlocked(int[] techIds, GameHistoryData history) {
        if (techIds == null) { return true; }
        foreach (int techId in techIds) {
            if (!history.TechUnlocked(techId)) { return false; }
        }
        return true;
    }

    /// <summary>
    /// 获取成长科技在原版“解锁”区域显示的实际效果。
    /// </summary>
    public static bool TryGetTechnologyUnlockText(TechProto tech, out string text) {
        int techId = tech?.ID ?? 0;
        text = techId switch {
            TFE遗迹测绘 => "FE.Ability.Survey.Effect".Translate(),
            TFE定向解析 => "FE.Ability.Analysis.Effect".Translate(),
            TFE休眠保护 => "FE.Ability.Hibernation.Effect".Translate(),
            TFE丰碑通关 => "FE.Ability.Monument.Effect".Translate(),
            TFE终极仓储 => "亚空间容量：无限".Translate(),
            > TFE分馏堆叠成长 and <= TFE分馏堆叠成长 + 5 =>
                string.Format("货物堆叠上限 +{0}".Translate(), techId <= TFE分馏堆叠成长 + 2 ? 2 : 4),
            > TFE交互站电力 and <= TFE交互站电力 + 5 =>
                string.Format("FE.Growth.StationPower".Translate(), techId == TFE交互站电力 + 5 ? 10 : (techId - TFE交互站电力) * 10),
            > TFE亚空间能效 + 1 and <= TFE亚空间能效 + 5 =>
                string.Format("FE.Growth.SubspaceEnergyReduction".Translate(),
                    SubspaceEnergyRatios[techId - TFE亚空间能效 - 2] - SubspaceEnergyRatios[techId - TFE亚空间能效 - 1]),
            > TFE高级矿物特质 and <= TFE高级矿物特质 + FiniteGrowthLevelCount => "珍奇矿物产量 +25%".Translate(),
            > TFE高级交互特质 and <= TFE高级交互特质 + FiniteGrowthLevelCount => "繁育平均产出 +0.25".Translate(),
            > TFE高级转化特质 and <= TFE高级转化特质 + FiniteGrowthLevelCount => "FE.Conversion.RecoveryUpgrade".Translate(),
            _ => null,
        };
        return text != null;
    }

    /// <summary>
    /// 注册第一页物流交互科技和第二页成长科技链。
    /// </summary>
    public static void AddTechs() {
        AddInfrastructureTechs();
        AddStackTechs();
        AddEfficiencyTechs();
        AddStationPowerTechs();
        AddAbilityTech(TFE遗迹测绘, "FE.Ability.Survey", "行星遗迹测绘", 0);
        AddAbilityTech(TFE定向解析, "FE.Ability.Analysis", "定向解析", 1);
        AddAbilityTech(TFE休眠保护, "FE.Ability.Hibernation", "生命塔休眠保护", 2);
        AddAbilityTech(TFE终极仓储, "终极仓储", "终极仓储", 3);
        AddAbilityTech(TFE丰碑通关, "FE.Ability.Monument", "丰碑工业突破", 4);
        AddFiniteSeries(TFE高级矿物特质, "FE高级矿物特质", "FE高级矿物特质描述",
            "Assets/fe/珍奇矿物增殖", 0);
        AddFiniteSeries(TFE高级交互特质, "FE高级交互特质", "FE高级交互特质描述",
            "Assets/fe/原胚繁育活性", 1);
        AddFiniteSeries(TFE高级转化特质, "FE高级转化特质", "FE高级转化特质描述",
            "Assets/fe/置换回收效率", 2);
    }

    /// <summary>
    /// 将已完成科技同步到全局堆叠和依赖系统。
    /// </summary>
    public static void SyncRuntimeEffects() {
        GameHistoryData history = GameMain.history;
        var previous = ProductionEffects;
        Volatile.Write(ref mineralTraitLevel, GetUnlockedLevel(TFE高级矿物特质, FiniteGrowthLevelCount));
        Volatile.Write(ref interactionTraitLevel, GetUnlockedLevel(TFE高级交互特质, FiniteGrowthLevelCount));
        Volatile.Write(ref conversionTraitLevel, GetUnlockedLevel(TFE高级转化特质, FiniteGrowthLevelCount));
        ultimateCapacity = history?.TechUnlocked(TFE终极仓储) == true;
        relicSurvey = history?.TechUnlocked(TFE遗迹测绘) == true;
        directedAnalysis = history?.TechUnlocked(TFE定向解析) == true;
        hibernationProtection = history?.TechUnlocked(TFE休眠保护) == true;
        monumentCompleted = history?.TechUnlocked(TFE丰碑通关) == true;
        Volatile.Write(ref subspaceEnergyRatio, SubspaceEnergyRatios[GetUnlockedLevel(TFE亚空间能效 + 1, 4)]);
        float miningScale = history?.miningSpeedScale ?? 1f;
        mineralOutputRatio = float.IsNaN(miningScale) || float.IsInfinity(miningScale) ? 1f : Math.Max(1f, miningScale);
        if (previous != ProductionEffects) { Production.NotifyChanged(); }
        int powerLevel = GetUnlockedLevel(TFE交互站电力, 4);
        int whiteLevels = Math.Max(0, GetCompletedLevel(TFE交互站电力 + 5) - 4);
        double powerRatio = (1d + powerLevel * (powerLevel + 1) * 0.05d + whiteLevels * 0.1d)
            * RelicBonuses.StationPowerMultiplier;
        if (InteractionStationPowerRatio != powerRatio) {
            InteractionStationPowerRatio = powerRatio;
            FE.Logic.Station.StationManager.UpdateHpAndEnergy();
        }
        if (history == null) {
            return;
        }

        StackingManager.ConfiguredMaxStack = StackingManager.ResearchMaxStack;
        StackingManager.SyncRuntimeState();
    }

    private static (int, int, int, float, bool) ProductionEffects =>
        (AdvancedMineralTraitLevel, AdvancedInteractionTraitLevel, AdvancedConversionTraitLevel, mineralOutputRatio, ultimateCapacity);

    /// <summary>切档时重置所有运行期缓存，避免新档载入前短暂读取旧档科技投影。</summary>
    public static void ResetRuntimeCache() {
        Volatile.Write(ref mineralTraitLevel, 0);
        Volatile.Write(ref interactionTraitLevel, 0);
        Volatile.Write(ref conversionTraitLevel, 0);
        ultimateCapacity = false;
        relicSurvey = false;
        directedAnalysis = false;
        hibernationProtection = false;
        monumentCompleted = false;
        Volatile.Write(ref subspaceEnergyRatio, 1d);
        mineralOutputRatio = 1f;
        if (InteractionStationPowerRatio != 1d) {
            InteractionStationPowerRatio = 1d;
            FE.Logic.Station.StationManager.UpdateHpAndEnergy();
        }
    }

    /// <summary>在所有模组原型修改完成后，按各页最终基准统一应用FE科技布局。</summary>
    public static void ApplyTechLayout() {
        LDB.techs.Select(TFE行星内物流交互).Position = GetInteractionTechPosition(false);
        LDB.techs.Select(TFE星际物流交互).Position = GetInteractionTechPosition(true);
        foreach (var entry in GrowthTechPositions) {
            LDB.techs.Select(entry.Key).Position = GetGrowthTechPosition(entry.Value.Row, entry.Value.Column);
        }
    }

    private static void AddInfrastructureTechs() {
        TechProto planetaryVanilla = LDB.techs.Select(T行星物流系统);
        TechProto planetary = FE.Lifecycle.FeatureBootstrap.Content.AddTech(
            TFE行星内物流交互, "T行星内物流交互", "行星内物流交互描述", "行星内物流交互结果",
            "Assets/fe/行星亚空间交互", [],
            [.. planetaryVanilla.Items], [.. planetaryVanilla.ItemPoints], planetaryVanilla.HashNeeded,
            [RFE行星内物流交互站], GetInteractionTechPosition(false)).SetPage(TechPage.Technology);
        planetary.PreTechsImplicit = [T行星物流系统];
        planetary.PropertyOverrideItems = [.. planetaryVanilla.PropertyOverrideItems];
        planetary.PropertyItemCounts = [.. planetaryVanilla.PropertyItemCounts];
        TechnologyTreePatch.RegisterNode(planetary);
        planetary.IconTag = "txxnjh";

        TechProto interstellarVanilla = LDB.techs.Select(T星际物流系统);
        TechProto interstellar = FE.Lifecycle.FeatureBootstrap.Content.AddTech(
            TFE星际物流交互, "T星际物流交互", "星际物流交互描述", "星际物流交互结果",
            "Assets/fe/星际亚空间交互", [],
            [.. interstellarVanilla.Items], [.. interstellarVanilla.ItemPoints], interstellarVanilla.HashNeeded,
            [RFE星际物流交互站], GetInteractionTechPosition(true)).SetPage(TechPage.Technology);
        interstellar.PreTechsImplicit = [T星际物流系统];
        interstellar.PropertyOverrideItems = [.. interstellarVanilla.PropertyOverrideItems];
        interstellar.PropertyItemCounts = [.. interstellarVanilla.PropertyItemCounts];
        TechnologyTreePatch.RegisterNode(interstellar);
        interstellar.IconTag = "txjjh";
    }

    /// <summary>红至绿矩阵各一次性降耗。</summary>
    private static void AddEfficiencyTechs() {
        var series = new GrowthTechSeries("FE亚空间能效", "FE亚空间能效描述", "Assets/fe/亚空间存取能效", 4);
        int previous = TFE行星内物流交互;
        for (int stage = 1; stage <= 4; stage++) {
            TechProto tech = RegisterGrowthTech(TFE亚空间能效 + stage + 1, series, previous, stage,
                FiniteGrowthCosts[stage], new GrowthTechLevel(stage, stage),
                nameKey: $"FE亚空间能效.T{TFE亚空间能效 + stage + 1}");
            tech.IconTag = $"fe-growth-{TFE亚空间能效}";
            previous = tech.ID;
        }
    }

    /// <summary>充电与储能按原始数值累加；白矩阵沿用原版无限科技等级范围。</summary>
    private static void AddStationPowerTechs() {
        var series = new GrowthTechSeries("FE交互站电力", "FE交互站电力描述", "Assets/fe/交互站电力", 5);
        int previous = TFE行星内物流交互;
        for (int stage = 1; stage <= 5; stage++) {
            TechProto tech = RegisterGrowthTech(TFE交互站电力 + stage, series, previous, stage,
                FiniteGrowthCosts[stage], new GrowthTechLevel(stage, stage == 5 ? 10000 : stage,
                    stage == 5 ? 10000 : 0));
            tech.IconTag = "fe-station-power";
            previous = tech.ID;
        }
    }

    private static void AddStackTechs() {
        var series = new GrowthTechSeries("FE分馏堆叠成长", "FE分馏堆叠成长描述",
            "Assets/fe/超级压缩技术", 3);
        int previousTech = 0;
        for (int level = 1; level <= 5; level++) {
            int techId = TFE分馏堆叠成长 + level;
            TechProto tech = RegisterGrowthTech(techId, series, previousTech,
                StackStages[level - 1], StackCosts[level - 1], new GrowthTechLevel(level, level));
            tech.IconTag = "fe-stack-growth";
            StackTechs[level] = tech;
            previousTech = techId;
        }
        ConfigureStackProgression();
    }

    private static void AddFiniteSeries(int baseTechId, string nameKey, string descriptionKey,
        string iconPath, int row) {
        var series = new GrowthTechSeries(nameKey, descriptionKey, iconPath, row);
        int previousTech = 0;
        for (int level = 1; level <= FiniteGrowthLevelCount; level++) {
            TechProto tech = RegisterGrowthTech(
                baseTechId + level, series, previousTech,
                level - 1, FiniteGrowthCosts[level - 1],
                new GrowthTechLevel(level, level));
            tech.IconTag = $"fe-growth-{baseTechId}";
            previousTech = tech.ID;
        }
    }

    private static TechProto RegisterGrowthTech(int techId, GrowthTechSeries series,
        int previousTech, int stage, int matrixCost, GrowthTechLevel levelDefinition, string nameKey = null) {
        TechProto reference = MatrixResearchCosts.GetReference(stage);
        string nodeNameKey = nameKey ?? $"{series.NameKey} {levelDefinition.Level}";
        TechProto tech = FE.Lifecycle.FeatureBootstrap.Content.AddTech(
            techId, nodeNameKey, series.DescriptionKey, "FE成长科技结果", series.IconPath,
            previousTech > 0 ? [previousTech] : [],
            (int[])reference.Items.Clone(), (int[])reference.ItemPoints.Clone(), reference.HashNeeded,
            [], GetGrowthTechPosition(series.Row, levelDefinition.Level - 1)).SetPage(TechPage.Upgrade);
        GrowthTechPositions[tech.ID] = (series.Row, levelDefinition.Level - 1);
        tech.Level = levelDefinition.Level;
        tech.MaxLevel = levelDefinition.MaxLevel;
        ResearchCosts[tech.ID] = (stage, matrixCost, levelDefinition.LinearCostIncrement);
        MatrixResearchCosts.Apply(tech, stage, matrixCost, levelDefinition.LinearCostIncrement,
            includePrerequisites: false);
        ApplyGrowthPrerequisites(tech);
        tech.AddItems = [];
        tech.AddItemCounts = [];
        TechnologyTreePatch.RegisterNode(tech);
        tech.IsObsolete = false;
        return tech;
    }

    /// <summary>外部研究资格仅作隐式门槛，避免跨页或跨区域拉线；每次重算矩阵成本后重新合入。</summary>
    private static void ApplyGrowthPrerequisites(TechProto tech) {
        int[] required = tech.ID switch {
            TFE分馏堆叠成长 + 1 => [3315, 3803, T信息矩阵],
            TFE亚空间能效 + 2 or TFE交互站电力 + 1 => [TFE行星内物流交互],
            _ => [],
        };
        if (required.Length == 0) { return; }
        tech.PreTechs = [];
        tech.PreTechsImplicit = (tech.PreTechsImplicit ?? []).Concat(required).Distinct().ToArray();
    }

    /// <summary>在其他模组改表结束后刷新成本、矩阵前置和物流科技的依赖关系。</summary>
    public static void FinalizeResearchCosts() {
        MatrixResearchCosts.InvalidatePrerequisiteCache();
        foreach (var entry in ResearchCosts) {
            TechProto tech = LDB.techs.Select(entry.Key);
            MatrixResearchCosts.Apply(tech, entry.Value.Stage, entry.Value.Budget, entry.Value.Increment);
            ApplyGrowthPrerequisites(tech);
            tech.Preload2();
        }
        foreach (var pair in new[] { (TFE行星内物流交互, T行星物流系统), (TFE星际物流交互, T星际物流系统) }) {
            TechProto tech = LDB.techs.Select(pair.Item1);
            TechProto reference = LDB.techs.Select(pair.Item2);
            tech.Items = (int[])reference.Items.Clone();
            tech.ItemPoints = (int[])reference.ItemPoints.Clone();
            tech.HashNeeded = reference.HashNeeded;
            tech.PropertyOverrideItems = (int[])reference.PropertyOverrideItems.Clone();
            tech.PropertyItemCounts = (int[])reference.PropertyItemCounts.Clone();
            tech.Preload2();
        }
        for (int id = 3311; id <= 3315; id++) {
            TechProto tech = LDB.techs.Select(id);
            MatrixResearchCosts.Retier(tech, 2);
            tech.Preload2();
        }
        for (int id = 3801; id <= 3803; id++) {
            TechProto tech = LDB.techs.Select(id);
            MatrixResearchCosts.Retier(tech, 2);
            // 分拣器资格只控制研究，不跨行绘制到运输站集装系列的长线。
            tech.PreTechs = (tech.PreTechs ?? []).Where(value => value != 3315 && (value is < 3508 or > 3510)).ToArray();
            tech.PreTechsImplicit = (tech.PreTechsImplicit ?? []).Append(3315).Distinct().ToArray();
            tech.Preload2();
        }
        RefreshStackTechLinks();
    }

    /// <summary>返回独立于科研材料的阶段身份，非成长科技返回零。</summary>
    private static int GetResearchStage(int techId) => ResearchCosts.TryGetValue(techId, out var cost)
        ? cost.Stage + 1 : 0;

    private static void RefreshStackTechLinks() {
        if (LDB.techs?.dataArray == null || LDB.techs.Select(TFE分馏堆叠成长 + 1) == null) {
            return;
        }

        int[] affectedTechIds = [
            3315, 3801, 3802, 3803, T信息矩阵, 3508, 3509, 3510, TFE行星内物流交互,
            TFE分馏堆叠成长 + 1,
            TFE分馏堆叠成长 + 2,
            TFE分馏堆叠成长 + 3,
            TFE分馏堆叠成长 + 4,
            TFE分馏堆叠成长 + 5,
        ];
        foreach (int techId in affectedTechIds) {
            LDB.techs.Select(techId)?.Preload2();
        }
        // 一次遍历原版科技目录建立后置关系，避免为每个受影响前置重复扫描全表。
        HashSet<int> affected = [.. affectedTechIds];
        Dictionary<int, List<int>> postsByPrerequisite = [];
        foreach (TechProto candidate in LDB.techs.dataArray) {
            if (candidate?.IsObsolete != false || candidate.PreTechs == null) { continue; }
            foreach (int prerequisiteId in candidate.PreTechs) {
                if (!affected.Contains(prerequisiteId)) { continue; }
                if (!postsByPrerequisite.TryGetValue(prerequisiteId, out List<int> posts)) {
                    postsByPrerequisite[prerequisiteId] = posts = [];
                }
                posts.Add(candidate.ID);
            }
        }
        foreach (int techId in affectedTechIds) {
            TechProto prerequisite = LDB.techs.Select(techId);
            if (prerequisite == null) {
                continue;
            }
            prerequisite.postTechArray = postsByPrerequisite.TryGetValue(techId, out List<int> posts)
                ? posts.Select(id => LDB.techs.Select(id)).ToArray()
                : [];
        }
        TechnologyTreePatch.InvalidateManagedConnCache();
    }

    /// <summary>读取多级节点已经完成的等级，未研究节点的初始 curLevel 不算完成。</summary>
    /// <param name="techId">科技原型身份。</param>
    /// <returns>已完成等级，尚未研究时为零。</returns>
    private static int GetCompletedLevel(int techId) {
        TechProto tech = LDB.techs.Select(techId);
        if (tech == null || GameMain.history?.techStates.TryGetValue(techId, out TechState state) != true) { return 0; }
        return state.unlocked ? state.maxLevel : state.curLevel > tech.Level ? state.curLevel - 1 : 0;
    }

    private static int GetUnlockedLevel(int baseTechId, int maxLevel) {
        GameHistoryData history = GameMain.history;
        if (history == null) {
            return 0;
        }
        int level = 0;
        for (int current = 1; current <= maxLevel; current++) {
            if (history.TechUnlocked(baseTechId + current)) {
                level = current;
            }
        }
        return level;
    }

    /// <summary>任务节点在第二页底部同排展示；不注册科研成本或可排队路线。</summary>
    private static void AddAbilityTech(int id, string name, string icon, int column) {
        TechProto tech = FE.Lifecycle.FeatureBootstrap.Content.AddTech(id, name, "FE.Ability.Description", "FE成长科技结果",
            $"Assets/fe/{icon}", [], [], [], 0, [], GetGrowthTechPosition(6, column)).SetPage(TechPage.Upgrade);
        tech.Level = 1;
        tech.MaxLevel = 1;
        TechnologyTreePatch.RegisterNode(tech);
        GrowthTechPositions[id] = (6, column);
    }

    /// <summary>获取第一页物流交互节点的空位，沿用当前启用模组的基础布局。</summary>
    /// <param name="interstellar">为true时定位星际交互，否则定位行星交互。</param>
    /// <returns>对应第一页基准的科技原型坐标。</returns>
    private static Vector2 GetInteractionTechPosition(bool interstellar) {
        if (GenesisBook.Enable) {
            return GetTechPosition(1, interstellar ? -6 : -7, -1);
        }
        if (OrbitalRing.Enable) {
            return GetTechPosition(1, interstellar ? -2 : -5, interstellar ? 13 : 5);
        }
        return GetTechPosition(1, -6, interstellar ? 8 : 6);
    }

    /// <summary>获取第二页成长节点的位置；深空元驱动链启用时，整个成长块下移两行。</summary>
    /// <param name="row">相对成长首行的行索引，向下为正。</param>
    /// <param name="column">矩阵或终极节点的列索引，向右为正。</param>
    /// <returns>当前第二页基准下的科技原型坐标。</returns>
    private static Vector2 GetGrowthTechPosition(int row, int column) =>
        GetTechPosition(2, FirstGrowthRow + row + (TheyComeFromVoid.Enable ? 2 : 0), column);

    /// <summary>以当前页基准科技的实际Position为原点，按4单位网格计算节点位置。</summary>
    /// <param name="page">玩家看到的页数，1为主科技页，2为升级页。</param>
    /// <param name="row">相对页基准的网格行，向下为正。</param>
    /// <param name="column">相对页基准的网格列，向右为正。</param>
    /// <returns>以游戏科技树坐标表示的位置。</returns>
    private static Vector2 GetTechPosition(int page, int row, int column) {
        int originTechId = page switch {
            1 => T戴森球计划,
            2 => T宇宙探索,
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, "科技页数必须为1或2。"),
        };
        return LDB.techs.Select(originTechId).Position + new Vector2(column * 4, -row * 4);
    }
}
