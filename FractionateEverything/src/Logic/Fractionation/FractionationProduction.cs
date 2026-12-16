using System;
using System.Collections.Generic;
using System.Linq;
using DSPCore;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Monument;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Items;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation;

/// <summary>只发布来源过滤完成后的运行目录，预注册中的展示配方不参与量化。</summary>
internal sealed class FractionationProduction : IProductionProcessProvider {
    private static IReadOnlyList<IProductionProcess> processes = Array.Empty<IProductionProcess>();

    private static readonly int[] CustomTowerItemIds = {
        IFE高级交互塔, IFE基础解析塔, IFE基础矿物塔, IFE高级转化塔, IFE高级矿物塔,
    };

    internal static IDisposable Register() {
        var mod = Lifecycle.FeatureBootstrap.Mod;
        var handles = new List<IDisposable>(CustomTowerItemIds.Length + 1) {
            mod.RegisterProductionProvider(new FractionationProduction()),
        };
        foreach (int towerId in CustomTowerItemIds) {
            handles.Add(mod.ExcludeVanillaProductionMachine(towerId, ERecipeType.Fractionate));
        }
        return new CompositeDisposable(handles);
    }

    private sealed class CompositeDisposable(IReadOnlyList<IDisposable> handles) : IDisposable {
        public void Dispose() {
            for (int i = handles.Count - 1; i >= 0; i--) {
                handles[i].Dispose();
            }
        }
    }

    public IEnumerable<IProductionProcess> GetProcesses() => processes;

    internal static void Rebuild() {
        var foods = LDB.items.dataArray.Where(item => item != null && MatrixNutrition.IsFood(item.ID))
            .OrderBy(item => item.ID).Select(item => new ProductionEnumOption(item.ID,
                string.IsNullOrWhiteSpace(item.Name) ? item.ID.ToString() : item.Name)).ToArray();
        // 契约没有实体坐标，食物及其点数按未喷涂的电磁矩阵起算，可独立覆盖。
        int defaultFood = MatrixNutrition.IsFood(I电磁矩阵) ? I电磁矩阵 : foods.FirstOrDefault()?.Value ?? 0;
        var food = defaultFood == 0 ? null : new ProductionParameterSpec("food", "FE.Production.Food",
            ProductionParameterKind.Enum, defaultFood, Options: foods, GetCurrentValue: _ => defaultFood);
        var result = new List<IProductionProcess>();
        foreach (WorldviewRecipe recipe in RecipeManager.WorldviewRecipes) {
            result.Add(new TowerProcess(recipe, food));
        }
        if (LDB.items.Exist(IFE丰碑结晶) && LDB.items.Exist(I射线接收站)) { result.Add(new CrystalReceiver()); }
        processes = result.AsReadOnly();
        Production.NotifyChanged();
    }

    private sealed class CrystalReceiver : IProductionProcess {
        public string ProcessId => "monument-receiver";
        public string OwnerModGuid => Lifecycle.FeatureBootstrap.Mod.Guid;
        public string Category => "Monument";
        public string DisplayNameKey => "FE.Monument.Crystal";
        public string IconPath => "Assets/fe/monument-crystal";
        public IReadOnlyList<int> MachineItemIds { get; } = Array.AsReadOnly(new[] { I射线接收站 });
        public ProductionMechanisms Mechanisms => ProductionMechanisms.None;
        public IReadOnlyList<ProductionParameterSpec> Parameters => Array.Empty<ProductionParameterSpec>();

        public ProductionRateResult Evaluate(int machineItemId, in ProductionEvalContext context) {
            if (machineItemId != I射线接收站 || context.History == null) { return ProductionRateResult.Unavailable; }
            double rate = MonumentReceivers.FullStrengthRate;
            return rate > 0d ? new ProductionRateResult([], [new(IFE丰碑结晶, rate)], 0, 0, MaxThroughputPerMinute: rate)
                : ProductionRateResult.Unavailable;
        }
    }

    private sealed class TowerProcess : IProductionProcess {
        private static readonly ProductionParameterSpec Stack = new("stack", "FE.Production.Stack",
            ProductionParameterKind.Enum, 1, Options: StackingManager.FractionatorStackOptions
                .Select(count => new ProductionEnumOption(count, count.ToString())).ToArray(),
            GetCurrentValue: history => history == null ? 1 : StackingManager.CurrentMaxStack);
        private static readonly ProductionParameterSpec Offering = new("offering", "FE.Production.Offering",
            ProductionParameterKind.IntRange, 0, 0, ResearchManager.MaxMemoryBoostTier,
            GetCurrentValue: history => history == null ? 0 : ResearchManager.MemoryBoostTier);
        private static readonly ProductionParameterSpec FoodPoints = new("foodPoints", "FE.Production.FoodPoints",
            ProductionParameterKind.IntRange, 0, 0, 10, GetCurrentValue: _ => 0);
        private readonly ProductionParameterSpec food;
        private readonly ProductionParameterSpec trait;
        private readonly WorldviewRecipe recipe;
        private readonly int machine;
        private readonly int mainCount;
        private readonly long workEnergy;
        private readonly long idleEnergy;

        internal TowerProcess(WorldviewRecipe recipe, ProductionParameterSpec food) {
            this.recipe = recipe;
            machine = recipe.RecipeType.GetSpriteItemId();
            MachineItemIds = Array.AsReadOnly(new[] { machine });
            ItemProto item = LDB.items.Select(recipe.IsAdvanced ? recipe.PrimaryProductId : recipe.PrimaryInputId);
            DisplayNameKey = recipe.IsAdvanced ? recipe.Name : item.Name;
            IconPath = item.IconPath;
            Mechanisms = ProductionMechanisms.BeltThroughput | ProductionMechanisms.SelfLooping
                | ProductionMechanisms.ProliferatorSpeed | ProductionMechanisms.UsesStandardProliferator;
            if (recipe.Kind is WorldviewRecipeKind.BasicMineral or WorldviewRecipeKind.RareCatalysis) {
                Mechanisms |= ProductionMechanisms.MiningSpeed;
            }
            List<ProductionParameterSpec> parameters = [Stack];
            if (recipe.IsAdvanced) {
                this.food = food;
                if (food != null) {
                    parameters.Add(food);
                    parameters.Add(FoodPoints);
                }
                parameters.Add(Offering);
                mainCount = recipe.Inputs.Where(input => input.ConsumeProbability >= 0.9999f).Sum(input => input.Count);
                if (recipe.Kind is WorldviewRecipeKind.RareCatalysis or WorldviewRecipeKind.EmbryoBreeding
                    || recipe.Products.Any(output => output.ScalesWithRecovery)) {
                    trait = new ProductionParameterSpec("trait", "FE.Production.Trait", ProductionParameterKind.IntRange,
                        0, 0, GrowthTechnologyManager.FiniteGrowthLevelCount,
                        GetCurrentValue: history => history == null ? 0 : recipe.TraitLevel);
                    parameters.Add(trait);
                }
            } else {
                PrefabDesc desc = LDB.items.Select(machine).prefabDesc;
                workEnergy = desc.workEnergyPerTick;
                idleEnergy = desc.idleEnergyPerTick;
            }
            Parameters = parameters.AsReadOnly();
        }

        public string ProcessId => recipe.StableId;
        public string OwnerModGuid => Lifecycle.FeatureBootstrap.Mod.Guid;
        public string Category => recipe.RecipeType.ToString();
        public string DisplayNameKey { get; }
        public string IconPath { get; }
        public IReadOnlyList<int> MachineItemIds { get; }
        public ProductionMechanisms Mechanisms { get; }
        public IReadOnlyList<ProductionParameterSpec> Parameters { get; }

        public ProductionRateResult Evaluate(int machineItemId, in ProductionEvalContext context) {
            bool live = context.History != null;
            double speed = context.FactorySpeedMultiplier ?? 1d;
            if (machineItemId != machine || !(context.BeltItemsPerMinute >= 0d) || !(speed > 0d) || double.IsInfinity(speed)
                || ProcessManager.MaxBeltSpeed <= 0 || recipe.IsAdvanced && food == null || live && !Unlocked(context.History)) {
                return ProductionRateResult.Unavailable;
            }
            // 带速已含回流与堆叠。高级塔仅主料推进进度，按整轮配比分摊同一份额度。
            double beltLimit = ProcessManager.MaxBeltSpeed * 60d * Stack.Resolve(context);
            double throughput = Math.Min(context.BeltItemsPerMinute, beltLimit * Math.Min(1d, speed));
            // 分馏器直接读货物点数，制造台的增产/加速模式不改变结果。
            int points = Math.Max(0, Math.Min(10, context.ProliferatorLevel));
            var net = new Dictionary<int, double>();
            if (recipe.Kind == WorldviewRecipeKind.BasicAnalysis) {
                if (!ResearchManager.TryGetAnalysisRates(recipe, context.History, throughput, net)) {
                    return ProductionRateResult.Unavailable;
                }
            } else {
                CalculateProduction(context, throughput, points, net);
            }
            List<ItemRate> inputs = [], outputs = [];
            foreach (var pair in net) {
                if (pair.Value < 0d) { inputs.Add(new(pair.Key, -pair.Value)); }
                if (pair.Value > 0d) { outputs.Add(new(pair.Key, pair.Value)); }
            }
            long work = recipe.IsAdvanced ? 0 : workEnergy * ProcessManager.GetPowerPermillage(machine, throughput / 60d, points) / 1000;
            return new ProductionRateResult(inputs, outputs, work * 60d, idleEnergy * 60d, MaxThroughputPerMinute: throughput);
        }

        private void CalculateProduction(in ProductionEvalContext context, double throughput, int points,
            Dictionary<int, double> net) {
            bool live = context.History != null;
            float bonus = (float)ProcessManager.MaxTableMilli(points);
            double successes;
            if (recipe.IsAdvanced) {
                int matrix = food.Resolve(context);
                double energy = AdvancedFractionatorRuntime.GetFoodEnergy(matrix, FoodPoints.Resolve(context), live);
                float boost = ResearchManager.BoostForTier(Offering.Resolve(context));
                float probability = AdvancedFractionatorRuntime.GetSuccessProbability(recipe, boost,
                    MatrixNutrition.GetSpeed(matrix) * (1f + bonus));
                successes = throughput / mainCount * probability;
                net[matrix] = -(successes * mainCount + AdvancedFractionatorRuntime.BaseMetabolismEnergyPerSecond * 60d) / energy;
            } else {
                successes = throughput * recipe.GetBasicSuccessProbability(bonus, includeRelics: live);
            }
            foreach (var input in recipe.Inputs) {
                double cost = successes * input.Count * AdvancedFractionatorRuntime.GetInputConsumeProbability(input, machine);
                Add(input.ItemId, -cost);
            }
            int level = trait?.Resolve(context) ?? 0;
            float mining = (float)context.MiningSpeedMultiplier;
            if (live && mining == 1f) { mining = context.History.miningSpeedScale; }
            if (!(mining >= 1f) || float.IsInfinity(mining)) { mining = 1f; }
            foreach (var output in recipe.Products) {
                float count = recipe.GetOutputPerSuccess(output, mining, level, live);
                Add(output.ItemId, successes * count * recipe.GetOutputProbability(output));
            }

            void Add(int id, double delta) {
                net.TryGetValue(id, out double previous);
                net[id] = previous + delta;
            }
        }

        private bool Unlocked(GameHistoryData history) => recipe.Kind switch {
            WorldviewRecipeKind.BasicAnalysis => history.recipeUnlocked != null && history.RecipeUnlocked(RFE基础解析塔),
            WorldviewRecipeKind.BasicMineral => history.recipeUnlocked != null && history.RecipeUnlocked(RFE基础矿物塔)
                && RecipeAvailabilityStore.IsAvailable(recipe),
            _ => recipe.IsUnlockedCached,
        };
    }
}
