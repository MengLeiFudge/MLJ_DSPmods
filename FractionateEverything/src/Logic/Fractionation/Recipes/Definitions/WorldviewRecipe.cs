using System;
using System.Collections.Generic;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Recipes;

/// <summary>
/// 配方的功能分类。
/// </summary>
public enum WorldviewRecipeKind {
    BasicMineral,
    BasicAnalysis,
    RareCatalysis,
    TowerCultivation,
    EmbryoBreeding,
    Replacement,
    /// <summary>白矩阵阶段恢复的丰碑弹药，允许矩阵作为独立反应物。</summary>
    Monument,
    /// <summary>三种高级塔混带归源，成功轮产出记忆源点。</summary>
    TowerConvergence,
}

/// <summary>生产配方的取得方式，与塔型和生产概率独立。</summary>
public enum RecipeUnlockTier {
    /// <summary>对应矩阵科技研究完成后恢复。</summary>
    Common,
    /// <summary>以唯一实物样本概率解析。</summary>
    Rare,
    /// <summary>由高级残页或持续献祭恢复。</summary>
    Legendary,
}

/// <summary>
/// 定义一项高级配方输入。消耗概率只在成功轮次结算。
/// </summary>
public sealed class WorldviewRecipeInput(int itemId, int count, float consumeProbability = 1f) {
    /// <summary>物品 ID。</summary>
    public int ItemId { get; } = itemId;

    /// <summary>每轮参与数量。</summary>
    public int Count { get; } = count;

    /// <summary>每个成功轮次的消耗概率。</summary>
    public float ConsumeProbability { get; } = consumeProbability;
}

/// <summary>
/// 定义一项高级配方产物。
/// </summary>
public sealed class WorldviewRecipeOutput(int itemId, float count, bool scalesWithRecovery = false, float weight = 1f) {
    /// <summary>物品 ID。</summary>
    public int ItemId { get; } = itemId;

    /// <summary>每个成功轮次的平均数量。</summary>
    public float Count { get; } = count;

    /// <summary>是否按高级转化塔的置换回收比例结算。</summary>
    public bool ScalesWithRecovery { get; } = scalesWithRecovery;
    /// <summary>随机候选的相对权重；普通多产物配方不使用此字段。</summary>
    public float Weight { get; } = weight;
}

/// <summary>
/// 使用稳定身份的多输入、多输出配方。
/// </summary>
public sealed class WorldviewRecipe : BaseRecipe {
    /// <summary>产物保存安全边界，为每件最多十点增产点预留整数空间；不是运行准入阈值。</summary>
    internal const int MaximumProductCount = int.MaxValue / 10;

    /// <summary>跨存档、蓝图和联机稳定的配方字符串 ID。</summary>
    public string StableId { get; }

    /// <summary>解析本配方所需的唯一实物样本，与生产输入输出独立定义。</summary>
    public int AnalysisItemId { get; set; }

    /// <summary>配方所属矩阵阶段，0 为开局，1～6 为蓝至白。</summary>
    public int ResearchStage { get; set; }

    /// <summary>稳定目录对应的研究层级；基础解析是处理入口，不参与解锁。</summary>
    public RecipeUnlockTier UnlockTier => Kind is WorldviewRecipeKind.BasicMineral or WorldviewRecipeKind.TowerCultivation or WorldviewRecipeKind.Monument
        ? RecipeUnlockTier.Common
        : Kind is WorldviewRecipeKind.EmbryoBreeding or WorldviewRecipeKind.TowerConvergence
            || StableId.StartsWith("mineral-memory:", StringComparison.Ordinal)
            ? RecipeUnlockTier.Legendary : RecipeUnlockTier.Rare;

    /// <summary>跨存档、蓝图和联机稳定的配方整数 ID。</summary>
    public int PersistentId { get; }

    /// <summary>原始名称；高级展示原型使用在 Awake 注册的完整翻译键。</summary>
    public string Name { get; }

    /// <summary>动态丰碑名称的显示覆盖，不参与原型注册。</summary>
    private string displayName;

    /// <summary>玩家可见配方名称，普通名称随当前语言翻译。</summary>
    public string DisplayName {
        get => displayName ?? Name.Translate();
        internal set => displayName = value;
    }

    /// <summary>配方类型。</summary>
    public override ERecipe RecipeType { get; }

    /// <summary>配方功能分类。</summary>
    public WorldviewRecipeKind Kind { get; }

    /// <summary>每轮成功率。</summary>
    public float CycleSuccessProbability { get; }

    private readonly Dictionary<int, WorldviewRecipeInput> inputByItemId = [];
    private readonly HashSet<int> productItemIds = [];
    private readonly float totalOutputWeight;
    private readonly double[] cumulativeOutputProbabilities;

    /// <summary>研究快照同步发布的解锁缓存，供高级塔多线程热路径无锁 O(1) 读取。</summary>
    internal volatile bool IsUnlockedCached;

    /// <summary>全部反应输入的固定顺序数组。</summary>
    internal WorldviewRecipeInput[] InputArray { get; }

    /// <summary>全部产物的固定顺序数组。</summary>
    internal WorldviewRecipeOutput[] ProductArray { get; }

    /// <summary>全部反应输入。</summary>
    public IReadOnlyList<WorldviewRecipeInput> Inputs => InputArray;

    /// <summary>全部产物。</summary>
    public IReadOnlyList<WorldviewRecipeOutput> Products => ProductArray;

    /// <summary>第一个输入的物品 ID；没有输入时为 0。</summary>
    public int PrimaryInputId => InputArray.Length > 0 ? InputArray[0].ItemId : 0;

    /// <summary>第一个产物的物品 ID；没有产物时为 0。</summary>
    public int PrimaryProductId => ProductArray.Length > 0 ? ProductArray[0].ItemId : 0;

    /// <summary>是否属于需要供养的高级配方。</summary>
    public bool IsAdvanced => Kind is not WorldviewRecipeKind.BasicMineral and not WorldviewRecipeKind.BasicAnalysis;

    /// <summary>解析样本使用研究域的价值损毁率，生产配方失败仍然回流。</summary>
    public override float DestroyRatio => Kind == WorldviewRecipeKind.BasicAnalysis
        && ResearchManager.TryGetAnalysisProbabilities(InputID, out _, out float ratio) ? ratio : 0f;

    /// <summary>
    /// 创建一张稳定配方。
    /// </summary>
    public WorldviewRecipe(string stableId, int persistentId, string name, ERecipe recipeType,
        WorldviewRecipeKind kind, float successProbability,
        IReadOnlyList<WorldviewRecipeInput> inputs, IReadOnlyList<WorldviewRecipeOutput> outputs)
        : base(inputs.Count > 0 ? inputs[0].ItemId : 0, successProbability,
            BuildBaseOutputs(outputs, kind), []) {
        StableId = stableId;
        AnalysisItemId = inputs.Count > 0 ? inputs[0].ItemId : 0;
        ResearchStage = kind == WorldviewRecipeKind.BasicMineral ? 0 : 2;
        PersistentId = persistentId;
        Name = name;
        RecipeType = recipeType;
        Kind = kind;
        CycleSuccessProbability = successProbability;
        InputArray = CopyToArray(inputs);
        ProductArray = CopyToArray(outputs);
        foreach (WorldviewRecipeInput input in InputArray) {
            inputByItemId[input.ItemId] = input;
        }
        foreach (WorldviewRecipeOutput output in ProductArray) {
            productItemIds.Add(output.ItemId);
            totalOutputWeight += output.Weight;
        }
        if (kind == WorldviewRecipeKind.Replacement && ProductArray.Length > 0 && totalOutputWeight > 0f) {
            cumulativeOutputProbabilities = new double[ProductArray.Length];
            double cumulative = 0d;
            for (int i = 0; i < ProductArray.Length; i++) {
                cumulative += ProductArray[i].Weight / (double)totalOutputWeight;
                cumulativeOutputProbabilities[i] = cumulative;
            }
            cumulativeOutputProbabilities[ProductArray.Length - 1] = 1d;
        }
    }

    /// <summary>
    /// 查询物品是否为本配方输入，并返回固定输入定义。
    /// </summary>
    internal bool TryGetInput(int itemId, out WorldviewRecipeInput input) =>
        inputByItemId.TryGetValue(itemId, out input);

    /// <summary>
    /// 判断物品是否属于本配方输入。
    /// </summary>
    internal bool ContainsInput(int itemId) => inputByItemId.ContainsKey(itemId);

    /// <summary>
    /// 判断物品是否属于本配方产物。
    /// </summary>
    internal bool ContainsProduct(int itemId) => productItemIds.Contains(itemId);

    /// <summary>当前影响成功轮产量的塔特质等级。</summary>
    internal int TraitLevel => Kind switch {
        WorldviewRecipeKind.RareCatalysis => GrowthTechnologyManager.AdvancedMineralTraitLevel,
        WorldviewRecipeKind.EmbryoBreeding => GrowthTechnologyManager.AdvancedInteractionTraitLevel,
        WorldviewRecipeKind.Replacement => GrowthTechnologyManager.AdvancedConversionTraitLevel,
        _ => 0,
    };

    /// <summary>成功轮实际产量；基础定义保持不变，运行与所有数值展示实时读取科技倍率。</summary>
    public float GetOutputPerSuccess(WorldviewRecipeOutput output) =>
        GetOutputPerSuccess(output, GrowthTechnologyManager.MineralOutputRatio, TraitLevel, true);

    internal float GetOutputPerSuccess(WorldviewRecipeOutput output, float miningRatio, int level, bool includeRelics) {
        if (Kind is WorldviewRecipeKind.BasicMineral or WorldviewRecipeKind.RareCatalysis) {
            float ratio = miningRatio;
            if (Kind == WorldviewRecipeKind.RareCatalysis) {
                ratio *= GrowthTechnologyManager.GetMineralTraitRatio(level, includeRelics);
            } else if (includeRelics && RelicBonuses.IsFluidMineral(output.ItemId)) {
                ratio *= RelicBonuses.FluidMineralOutputMultiplier;
            }
            return output.Count * ratio;
        }
        if (Kind == WorldviewRecipeKind.EmbryoBreeding && output.ItemId == IFE通用原胚) {
            return GrowthTechnologyManager.GetBreedingOutput(level, includeRelics);
        }
        return output.ScalesWithRecovery ? output.Count * GrowthTechnologyManager.GetRecoveryRatio(level, includeRelics) : output.Count;
    }

    /// <summary>每次成功选中该候选的概率；非转化配方同时产出所有定义产物。</summary>
    public float GetOutputProbability(WorldviewRecipeOutput output) {
        if (Kind != WorldviewRecipeKind.Replacement) { return 1f; }
        return totalOutputWeight > 0f ? output.Weight / totalOutputWeight : 0f;
    }

    /// <summary>长期平均产量，用于速率、图鉴和离线导出，不作为单次抽中产量。</summary>
    public float GetExpectedOutputPerSuccess(WorldviewRecipeOutput output) =>
        GetOutputPerSuccess(output) * GetOutputProbability(output);

    /// <summary>一次成功独立选择一个候选，使用构造期预计算的累积概率表 O(K) 抽取，最后一项吸收浮点尾差。</summary>
    internal WorldviewRecipeOutput SelectOutput(ref uint seed) {
        double roll = GetRandDouble(ref seed);
        if (cumulativeOutputProbabilities != null) {
            for (int i = 0; i < cumulativeOutputProbabilities.Length; i++) {
                if (roll < cumulativeOutputProbabilities[i]) { return ProductArray[i]; }
            }
        }
        return ProductArray[ProductArray.Length - 1];
    }

    /// <summary>计算基础生产配方的实际成功率，供批量结算与塔窗口共用。</summary>
    internal float GetBasicSuccessProbability(float pointsBonus, float successBoost = 0f, bool includeRelics = true) {
        float probability = CycleSuccessProbability;
        if (includeRelics && Kind == WorldviewRecipeKind.BasicMineral) {
            probability += RelicBonuses.BasicMineralSuccessBonus;
        }
        return Math.Min(1f, probability * (1f + pointsBonus) * (1f + successBoost));
    }

    /// <inheritdoc />
    public override FractionationBatchResult GetOutputsBatchFast(ref uint seed, float pointsBonus,
        float successBoost, int batchCount, int batchInputInc, ref int fluidInputInc,
        ProductOutputBuffer outputs) {
        outputs.Clear();
        if (batchCount <= 0) {
            return default;
        }

        if (Kind == WorldviewRecipeKind.BasicAnalysis) {
            AnalysisBatchResult result = ResearchManager.ProcessAnalysisBatch(InputID, batchCount, ref seed);
            int returnedCount = batchCount - result.ConsumedCount - result.ReturnedSampleCount;
            if (result.ProductCount > 0) { outputs.Add(true, result.ProductItemId, result.ProductCount); }
            fluidInputInc = Math.Max(0, fluidInputInc - batchInputInc);
            int passThroughInc = batchInputInc > 0 && returnedCount > 0
                ? (int)((long)batchInputInc * returnedCount / batchCount)
                : 0;
            return new FractionationBatchResult {
                InputRemoveCount = batchCount,
                ConsumedRegisterCount = result.ConsumedCount,
                SuccessCount = result.SuccessCount,
                ReturnedProductCount = result.ReturnedSampleCount,
                PassThroughCount = returnedCount,
                PassThroughInc = passThroughInc,
            };
        }

        int successCount = RollExpected(ref seed, batchCount * GetBasicSuccessProbability(pointsBonus, successBoost));
        double perSuccess = GetOutputPerSuccess(ProductArray[0]);
        // 只限制极端科技下的整数表示范围；正常产物准入仍由塔在批次开始前判断。
        if (perSuccess > 0d) { successCount = (int)Math.Min(successCount, Math.Floor(MaximumProductCount / perSuccess)); }
        int passThroughCount = batchCount - successCount;
        if (successCount > 0) {
            outputs.Add(true, InputID, RollExpected(ref seed, successCount * perSuccess));
        }

        fluidInputInc = Math.Max(0, fluidInputInc - batchInputInc);
        int mineralPassThroughInc = batchInputInc > 0 && passThroughCount > 0
            ? (int)((long)batchInputInc * passThroughCount / batchCount)
            : 0;
        return new FractionationBatchResult {
            InputRemoveCount = batchCount,
            ConsumedRegisterCount = successCount,
            SuccessCount = successCount,
            PassThroughCount = passThroughCount,
            PassThroughInc = mineralPassThroughInc,
        };
    }

    /// <summary>
    /// 按长期期望值和单个随机数结算一种结果数量。
    /// </summary>
    public static int RollExpected(ref uint seed, double expectedCount) {
        if (expectedCount <= 0d) {
            return 0;
        }
        if (expectedCount >= int.MaxValue) {
            return int.MaxValue;
        }
        return (int)(expectedCount + GetRandDouble(ref seed));
    }

    private static T[] CopyToArray<T>(IReadOnlyList<T> source) {
        if (source == null || source.Count == 0) {
            return Array.Empty<T>();
        }
        T[] result = new T[source.Count];
        for (int i = 0; i < source.Count; i++) {
            result[i] = source[i];
        }
        return result;
    }

    private static List<OutputInfo> BuildBaseOutputs(IReadOnlyList<WorldviewRecipeOutput> outputs, WorldviewRecipeKind kind) {
        List<OutputInfo> result = [];
        foreach (WorldviewRecipeOutput output in outputs) {
            float totalWeight = 0f;
            foreach (WorldviewRecipeOutput candidate in outputs) { totalWeight += candidate.Weight; }
            result.Add(new OutputInfo(kind == WorldviewRecipeKind.Replacement ? output.Weight / totalWeight : 1f, output.ItemId, output.Count));
        }
        return result;
    }
}
