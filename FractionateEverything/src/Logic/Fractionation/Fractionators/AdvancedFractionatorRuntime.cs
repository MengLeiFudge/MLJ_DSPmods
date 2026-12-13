using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Fractionation.Recipes;
using UnityEngine;
using static FE.Logic.Fractionation.Fractionators.ProcessManager;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>高级塔运行状态；显示文本和配色由界面映射，不参与业务判断。</summary>
public enum AdvancedTowerStatus {
    /// <summary>实例尚未建立。</summary>
    AwaitingNourishment,
    /// <summary>食物能量耗尽，需要矩阵供养。</summary>
    MissingMatrix,
    /// <summary>尚未选择配方。</summary>
    AwaitingRecipe,
    /// <summary>配方原料不足。</summary>
    MissingInput,
    /// <summary>流动输出缓存已满。</summary>
    FlowOutputBlocked,
    /// <summary>产物输出缓存已满。</summary>
    ProductOutputBlocked,
    /// <summary>正常运行。</summary>
    Running = 7,
}

/// <summary>
/// 一座高级分馏塔的多输入、多输出、食物能量和配方状态。
/// </summary>
public sealed class AdvancedFractionatorState {
    /// <summary>选定配方的稳定整数 ID；0 表示未选择。</summary>
    public int SelectedRecipeId;

    /// <summary>是否等待整堆后向传送带输出。</summary>
    public bool RequireFullStackOutput = true;

    /// <summary>反应输入数量。</summary>
    public readonly Dictionary<int, int> Inputs = [];

    /// <summary>每种反应输入的等效货物堆数；部分消耗按件数比例扣减，用于保留真实平均堆叠。</summary>
    public readonly Dictionary<int, double> InputCargo = [];

    /// <summary>实例锁内复用的待排空物品键；跨输入与旧食物缓存复用，不写入存档或联机状态。</summary>
    internal readonly List<int> UnprocessedInputIds = [];

    /// <summary>实例锁内复用的生产/消耗统计批量提交缓冲，减少行星级统计数组锁争用；不持久化。</summary>
    internal readonly List<(int ItemId, int Count)> PendingRegisterBuffer = [];

    /// <summary>按 SelectedRecipeId 缓存的配方引用，避免热路径每帧查表；不持久化。</summary>
    internal int CachedRecipeId;
    internal WorldviewRecipe CachedRecipe;

    /// <summary>最近半秒实际配对轮数/秒，供产物估算使用，不包含未配对回流。</summary>
    public double ProcessingRate;

    /// <summary>每半秒发布的实际矩阵消耗件数/秒，取最近四个半秒的均值。</summary>
    public double FoodConsumptionRate;

    /// <summary>主料及待排空输入已推进但尚未结算的件数；实物仍在Inputs中，进度不得超过库存。</summary>
    public readonly Dictionary<int, double> InputProgress = [];

    /// <summary>最近半秒各主料实际经过件数/秒，包括配对反应和未配对回流。</summary>
    public readonly Dictionary<int, double> InputRates = [];

    /// <summary>当前半秒窗口的经过件数与配对轮数；仅主机累计，不持久化。</summary>
    internal readonly Dictionary<int, int> InputFlowCounts = [];
    internal int FlowSampleTicks;
    internal int FlowSampleRounds;
    internal double FlowSampleFoodItems;
    /// <summary>最近的半秒耗糖样本，仅主机采样，不持久化。</summary>
    internal double[] FoodRateSamples;
    internal int FoodRateSampleIndex;
    internal int FoodRateSampleCount;
    /// <summary>两个侧面流出口共享的货物发送额度，最多积攒一堆；不持久化。</summary>
    internal double FlowOutputCredit;
    /// <summary>满缓存时已借用一次整堆收料空间，待侧面成功出货后归还。换配方保留，随库存保存。</summary>
    internal bool CirculationIntakePending;

    /// <summary>反应输入增产点。</summary>
    public readonly Dictionary<int, int> InputInc = [];

    /// <summary>尚未转化为食物能量的矩阵食物数量。</summary>
    public readonly Dictionary<int, int> Foods = [];

    /// <summary>备用矩阵增产点，点燃时增加该件能量，取出或拆除时原样返还。</summary>
    public readonly Dictionary<int, int> FoodInc = [];

    /// <summary>配方产物数量。</summary>
    public readonly Dictionary<int, int> Products = [];

    /// <summary>手动放入产物缓存的增产点；反应生成的新产物不附带增产点。</summary>
    public readonly Dictionary<int, int> ProductInc = [];

    /// <summary>非目标物品和失败轮流动输出数量。</summary>
    public readonly Dictionary<int, int> FlowOutputs = [];

    /// <summary>流动输出增产点。</summary>
    public readonly Dictionary<int, int> FlowOutputInc = [];

    /// <summary>正在消化的一件矩阵；0表示消化槽为空。</summary>
    public int DigestingItemId;

    /// <summary>当前件以基础能量计的余额，实际续航随遗物倍率变化。</summary>
    public double DigestingEnergy;

    /// <summary>当前件点燃时的增产点，只增加可用能量。</summary>
    public int DigestingInc;

    /// <summary>当前消化物的本地代次，用于取消已经换件的长按操作；不持久化。</summary>
    internal long DigestionVersion;

    /// <summary>按比例轮询产物的游标。</summary>
    public int OutputCursor;

    /// <summary>按配方输入顺序轮询流动输出的游标。</summary>
    public int FlowOutputCursor;

    /// <summary>实例有待广播的食物能量、配方或缓存变化；在实例锁内写入，切档不持久化。</summary>
    internal bool SnapshotDirty = true;
}

/// <summary>
/// 三类高级塔的多输入反应运行时。
/// </summary>
public static partial class AdvancedFractionatorRuntime {
    /// <summary>原版进度镜像的满轮刻度；高级塔实际按各主料的件数进度结算。</summary>
    private const int ProgressPerRound = 10000;
    /// <summary>每种主料的件数准入阈值为40乘当前集装层数；货物数只参与速度计算。</summary>
    public static int InputCapacity => FractionatorManager.VanillaFluidInputCargoMax * StackingManager.CurrentMaxStack;
    /// <summary>持续缺少食物能量时，扣完一个最大耐久所需的秒结算次数。</summary>
    private const int StarvationSecondsToDestroy = 360;
    /// <summary>读档安全边界覆盖最后一批越阈值的缓存，包含最多两批主料；不按尚未同步的当前集装裁剪。</summary>
    private const int MaximumBufferCapacity = (FractionatorManager.VanillaFluidInputCargoMax * 2 + ProcessManager.BufferStackCount + 1) * StackingManager.AbsoluteMaxStack;
    private const int MaximumStateCount = 1000000;
    private const int MaximumDictionaryEntryCount = 12000;
    private static readonly ConcurrentDictionary<(int planetId, int fractionatorId), AdvancedFractionatorState>
        States = [];

    private sealed class PlanetAdvancedStateArray {
        public readonly object SyncRoot = new();
        public AdvancedFractionatorState[] Buffer = [];
    }

    private static readonly ConcurrentDictionary<int, PlanetAdvancedStateArray> StateArraysByPlanet = [];
    private static int stateArrayGeneration;
    [ThreadStatic] private static int cachedStatePlanetId;
    [ThreadStatic] private static int cachedStateGeneration;
    [ThreadStatic] private static PlanetAdvancedStateArray cachedStateArray;

    private static PlanetAdvancedStateArray GetPlanetStateArray(int planetId) {
        int generation = Volatile.Read(ref stateArrayGeneration);
        if (cachedStateArray != null && cachedStatePlanetId == planetId && cachedStateGeneration == generation) {
            return cachedStateArray;
        }
        cachedStateArray = StateArraysByPlanet.GetOrAdd(planetId, static _ => new PlanetAdvancedStateArray());
        cachedStatePlanetId = planetId;
        cachedStateGeneration = generation;
        return cachedStateArray;
    }

    private static bool RemoveState((int planetId, int fractionatorId) key, out AdvancedFractionatorState state) {
        bool removed = States.TryRemove(key, out state);
        if (StateArraysByPlanet.TryGetValue(key.planetId, out PlanetAdvancedStateArray stateArray)) {
            lock (stateArray.SyncRoot) {
                if ((uint)key.fractionatorId < (uint)stateArray.Buffer.Length) {
                    Volatile.Write(ref stateArray.Buffer[key.fractionatorId], null);
                }
            }
        }
        return removed;
    }

    private static void ClearAllPlanetStateArrays() {
        foreach (PlanetAdvancedStateArray stateArray in StateArraysByPlanet.Values) {
            lock (stateArray.SyncRoot) {
                stateArray.Buffer = [];
            }
        }
        StateArraysByPlanet.Clear();
        Interlocked.Increment(ref stateArrayGeneration);
        cachedStateArray = null;
    }

    internal static bool HasPositiveRate(Dictionary<int, double> rates) {
        foreach (KeyValuePair<int, double> pair in rates) {
            if (pair.Value > 0d) {
                return true;
            }
        }
        return false;
    }

    /// <summary>供窗口与汇总页共用的工作状态，按食物能量、配方、原料和输出空间区分原因。</summary>
    /// <param name="state">高级塔状态。</param>
    /// <returns>与显示语言无关的运行状态。</returns>
    public static AdvancedTowerStatus GetOperatingStatus(AdvancedFractionatorState state) {
        if (state == null) { return AdvancedTowerStatus.AwaitingNourishment; }
        lock (state) {
            if (state.DigestingEnergy <= 0d) { return AdvancedTowerStatus.MissingMatrix; }
            return GetProcessingStatus(state);
        }
    }

    /// <summary>独立读取配方处理状态；食物供养由窗口另一行显示。</summary>
    public static AdvancedTowerStatus GetProcessingStatus(AdvancedFractionatorState state) {
        if (state == null) { return AdvancedTowerStatus.AwaitingRecipe; }
        lock (state) {
            WorldviewRecipe recipe = GetCachedRecipe(state);
            if (recipe == null || !recipe.IsUnlockedCached) {
                return AdvancedTowerStatus.AwaitingRecipe;
            }
            if (HasBlockedProduct(state, recipe)) { return AdvancedTowerStatus.ProductOutputBlocked; }
            if (!CanProcessFlowOutputs(state, recipe)) { return AdvancedTowerStatus.FlowOutputBlocked; }
            int rounds = GetAvailableRounds(state, recipe);
            if (rounds <= 0) { return AdvancedTowerStatus.MissingInput; }
            return AdvancedTowerStatus.Running;
        }
    }

    /// <summary>可见页面按低频请求统计现有运行状态，不扫描银河全部建筑。</summary>
    /// <returns>按塔体类型分组的数量与异常计数。</returns>
    public static Dictionary<(int PlanetId, int ItemId), (int Total, int Hungry, int Missing, int Blocked)> GetTowerSummary() {
        var result = new Dictionary<(int PlanetId, int ItemId), (int Total, int Hungry, int Missing, int Blocked)>();
        foreach (var pair in States) {
            PlanetFactory factory = GameMain.galaxy?.PlanetById(pair.Key.planetId)?.factory;
            var system = factory?.factorySystem;
            int id = pair.Key.fractionatorId;
            if (system == null || id <= 0 || id >= system.fractionatorCursor) { continue; }
            int entity = system.fractionatorPool[id].entityId;
            if (entity <= 0 || entity >= factory.entityPool.Length) { continue; }
            var key = (pair.Key.planetId, (int)factory.entityPool[entity].protoId);
            result.TryGetValue(key, out var counts);
            counts.Total++;
            switch (GetOperatingStatus(pair.Value)) {
                case AdvancedTowerStatus.MissingMatrix: counts.Hungry++; break;
                case AdvancedTowerStatus.MissingInput: counts.Missing++; break;
                case AdvancedTowerStatus.FlowOutputBlocked:
                case AdvancedTowerStatus.ProductOutputBlocked: counts.Blocked++; break;
            }
            result[key] = counts;
        }
        return result;
    }

    /// <summary>获取指定实例状态；不存在时创建。</summary>
    public static AdvancedFractionatorState GetOrCreateState(PlanetFactory factory, int fractionatorId) =>
        FindState(factory, fractionatorId, create: true);

    /// <summary>获取指定实例状态；不存在时返回 null。</summary>
    public static AdvancedFractionatorState GetState(PlanetFactory factory, int fractionatorId) =>
        factory == null || fractionatorId <= 0 ? null : FindState(factory, fractionatorId, create: false);

    private static AdvancedFractionatorState FindState(PlanetFactory factory, int fractionatorId, bool create) {
        int planetId = factory?.planetId ?? 0;
        var key = (planetId, fractionatorId);
        FractionatorComponent[] pool = factory?.factorySystem?.fractionatorPool;
        if (planetId <= 0 || pool == null || fractionatorId <= 0 || fractionatorId >= pool.Length
            || pool[fractionatorId].id != fractionatorId) {
            return create ? States.GetOrAdd(key, static _ => new AdvancedFractionatorState())
                : States.TryGetValue(key, out AdvancedFractionatorState stored) ? stored : null;
        }

        PlanetAdvancedStateArray stateArray = GetPlanetStateArray(planetId);
        AdvancedFractionatorState[] buffer = Volatile.Read(ref stateArray.Buffer);
        if (fractionatorId < buffer.Length) {
            AdvancedFractionatorState cached = Volatile.Read(ref buffer[fractionatorId]);
            if (cached != null) { return cached; }
        }

        lock (stateArray.SyncRoot) {
            AdvancedFractionatorState state;
            if (create) {
                state = States.GetOrAdd(key, static _ => new AdvancedFractionatorState());
            } else if (!States.TryGetValue(key, out state)) {
                return null;
            }
            buffer = stateArray.Buffer;
            // 用实际工厂池定容量。读档和联机快照里的身份只用于字典查找。
            if (fractionatorId >= buffer.Length) {
                Array.Resize(ref buffer, pool.Length);
                Volatile.Write(ref stateArray.Buffer, buffer);
            }
            Volatile.Write(ref buffer[fractionatorId], state);
            return state;
        }
    }

    /// <summary>
    /// 从高级塔的配方产物或流动输出缓存取出物品。
    /// </summary>
    public static int TakeOutput(PlanetFactory factory, int fractionatorId, int itemId, int count,
        bool flowOutput, out int takenInc) {
        takenInc = 0;
        if (NebulaMultiplayerModAPI.IsClient || factory == null || count <= 0 || itemId <= 0) {
            return 0;
        }
        AdvancedFractionatorState state = GetState(factory, fractionatorId);
        if (state == null) {
            return 0;
        }
        lock (state) {
            Dictionary<int, int> source = flowOutput ? state.FlowOutputs : state.Products;
            if (!source.TryGetValue(itemId, out int stored) || stored <= 0) {
                return 0;
            }
            int taken = Math.Min(stored, count);
            takenInc = TakeCount(source, flowOutput ? state.FlowOutputInc : state.ProductInc, itemId, taken);
            state.SnapshotDirty = true;
            return taken;
        }
    }

    /// <summary>
    /// 选择高级配方。共同输入与食物能量保留，旧输入转到流动输出，旧产物继续从正面排出。
    /// </summary>
    public static bool SetSelectedRecipe(PlanetFactory factory, int fractionatorId, int persistentRecipeId) {
        if (factory == null || fractionatorId <= 0
            || fractionatorId >= factory.factorySystem.fractionatorPool.Length) {
            return false;
        }
        ref FractionatorComponent fractionator = ref factory.factorySystem.fractionatorPool[fractionatorId];
        if (fractionator.id != fractionatorId || fractionator.entityId <= 0
            || fractionator.entityId >= factory.entityPool.Length) {
            return false;
        }
        int buildingId = factory.entityPool[fractionator.entityId].protoId;
        WorldviewRecipe recipe = RecipeManager.GetRecipe(persistentRecipeId);
        if (persistentRecipeId != 0 && recipe == null) {
            return false;
        }
        if (recipe != null
            && (!recipe.IsAdvanced
                || recipe.RecipeType != FractionatorTowerCatalog.GetRecipeType(buildingId)
                || !ResearchManager.IsContentUnlocked(recipe.StableId))) {
            return false;
        }

        AdvancedFractionatorState state = GetOrCreateState(factory, fractionatorId);
        lock (state) {
            ResetInputFlow(state);
            state.SnapshotDirty = true;
            state.SelectedRecipeId = persistentRecipeId;
            state.CachedRecipeId = persistentRecipeId;
            state.CachedRecipe = recipe;
            state.OutputCursor = 0;
            state.FlowOutputCursor = 0;
            fractionator.progress = 0;
            MirrorVanillaFields(ref fractionator, state, recipe, factory.entitySignPool, fractionator.entityId, buildingId);
        }
        return true;
    }

    private static WorldviewRecipe GetCachedRecipe(AdvancedFractionatorState state) {
        int recipeId = state.SelectedRecipeId;
        if (recipeId <= 0) {
            state.CachedRecipeId = 0;
            state.CachedRecipe = null;
            return null;
        }
        if (state.CachedRecipeId == recipeId && state.CachedRecipe != null) {
            return state.CachedRecipe;
        }
        WorldviewRecipe recipe = RecipeManager.GetRecipe(recipeId);
        state.CachedRecipeId = recipeId;
        state.CachedRecipe = recipe;
        return recipe;
    }

    /// <summary>
    /// 替代原版单输入 InternalUpdate，处理高级塔全部实体状态。
    /// </summary>
    public static uint InternalUpdate(ref FractionatorComponent fractionator, PlanetFactory factory,
        SignData[] signPool, int[] productRegister, int[] consumeRegister) {
        int entityId = fractionator.entityId;
        if (entityId <= 0 || entityId >= factory.entityPool.Length) {
            return 0;
        }
        int buildingId = factory.entityPool[entityId].protoId;
        AdvancedFractionatorState state = GetOrCreateState(factory, fractionator.id);
        if (NebulaMultiplayerModAPI.IsClient) {
            lock (state) {
                WorldviewRecipe clientRecipe = GetCachedRecipe(state);
                fractionator.isWorking = state.ProcessingRate > 0d || HasPositiveRate(state.InputRates);
                MirrorVanillaFields(ref fractionator, state, clientRecipe, signPool, entityId, buildingId);
            }
            return fractionator.isWorking ? 1U : 0U;
        }

        lock (state) {
            WorldviewRecipe selectedRecipe = GetCachedRecipe(state);
            WorldviewRecipe recipe = selectedRecipe;
            if (recipe == null || recipe.RecipeType != FractionatorTowerCatalog.GetRecipeType(buildingId)
                || !recipe.IsUnlockedCached) {
                // 暂时不可运行不能抹去玩家选择；恢复目录或研究状态后仍使用同一配方。
                recipe = null;
            }

            CargoTraffic cargoTraffic = factory.cargoTraffic;
            double cargoRate = GetInputCargoRate(in fractionator, cargoTraffic);
            state.FlowOutputCredit = Math.Min(1d, state.FlowOutputCredit + cargoRate / 60d);
            // 先排产物，再判断本帧是否只能直通；排出使阈值恢复后立即允许正常进料。
            if (fractionator.belt0 > 0 && fractionator.isOutput0) {
                state.SnapshotDirty |= TryOutputProducts(state, recipe, cargoTraffic, fractionator.belt0,
                    Math.Max(1, StackingManager.CurrentMaxStack));
            }
            bool passthrough = recipe != null && HasBlockedProduct(state, recipe);
            bool hasFlowOutput = fractionator.belt1 > 0 && fractionator.isOutput1
                || fractionator.belt2 > 0 && fractionator.isOutput2;
            HandleSidePort(state, recipe, cargoTraffic, fractionator.belt1, fractionator.isOutput1, passthrough, hasFlowOutput);
            HandleSidePort(state, recipe, cargoTraffic, fractionator.belt2, fractionator.isOutput2, passthrough, hasFlowOutput);
            EnsureDigestingFood(state, consumeRegister);

            float sacrificeBoost = ResearchManager.GetAdvancedTowerSacrificeBoost(buildingId);
            float durabilityEfficiency = GetDurabilityEfficiency(factory, entityId, state);
            int availableRounds = recipe == null ? 0 : GetAvailableRounds(state, recipe);
            bool canWork = recipe != null && availableRounds > 0 && durabilityEfficiency > 0f
                && !passthrough && CanProcessFlowOutputs(state, recipe);
            int rounds = 0;
            int successfulRounds = 0;
            int readyRounds = AdvanceInputFlows(state, recipe, durabilityEfficiency, cargoRate, passthrough);
            if (canWork) {
                rounds = Math.Min(readyRounds, availableRounds);
                if (rounds > 0) {
                    successfulRounds = SettleRounds(ref fractionator.seed, state, recipe, rounds, buildingId,
                        sacrificeBoost, productRegister, consumeRegister);
                    state.SnapshotDirty = true;
                }
            }
            bool flowing = DrainUnpairedInputs(state, recipe, passthrough);
            fractionator.fractionSuccess = successfulRounds > 0;
            fractionator.isWorking = canWork || flowing;
            if (!canWork) { ConsumeFoodEnergy(state, IdleFoodEnergyPerSecond / 60d, consumeRegister); }
            EnsureDigestingFood(state, consumeRegister);
            UpdateFlowRates(state, recipe, rounds);
            ApplyDigestionDurability(factory, entityId, state);
            MirrorVanillaFields(ref fractionator, state, selectedRecipe, signPool, entityId, buildingId);
            return fractionator.isWorking ? 1U : 0U;
        }
    }

    /// <summary>
    /// 拆除高级塔时将缓存内容返还到玩家背包，并移除实体状态。
    /// </summary>
    public static void ReturnAndRemoveState(PlanetFactory factory, int fractionatorId,
        bool returnContents = true, Player player = null) {
        if (factory == null || fractionatorId <= 0) {
            return;
        }
        if (!RemoveState((factory.planetId, fractionatorId), out AdvancedFractionatorState state)) {
            return;
        }
        if (NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsClient) {
            RemovedStates[(factory.planetId, fractionatorId)] = 0;
        }
        if (!returnContents) {
            return;
        }
        lock (state) {
            ReturnDictionary(player ?? GameMain.mainPlayer, state.Inputs, state.InputInc);
            ReturnDictionary(player ?? GameMain.mainPlayer, state.Foods, state.FoodInc);
            ReturnDictionary(player ?? GameMain.mainPlayer, state.Products, state.ProductInc);
            ReturnDictionary(player ?? GameMain.mainPlayer, state.FlowOutputs, state.FlowOutputInc);
        }
    }

    /// <summary>侧口接收整堆或排出流动物；超量食物与反应物均保留增产点侧流。</summary>
    private static void HandleSidePort(AdvancedFractionatorState state, WorldviewRecipe recipe,
        CargoTraffic cargoTraffic, int beltId, bool isOutput, bool passthrough, bool hasFlowOutput) {
        if (beltId <= 0) {
            return;
        }
        if (isOutput) {
            state.SnapshotDirty |= TryOutput(state, recipe, cargoTraffic, beltId);
            return;
        }

        for (int i = 0; i < 2; i++) {
            if (!TryReceiveCargo(state, recipe, cargoTraffic, beltId, passthrough, hasFlowOutput)) { break; }
        }
    }

    private static void MoveIncoming(ref int remainingCount, ref int remainingInc,
        Dictionary<int, int> targetCounts, Dictionary<int, int> targetIncs, int itemId, int count) {
        int moved = Math.Min(Math.Max(0, count), remainingCount);
        if (moved <= 0) {
            return;
        }
        int movedInc = remainingCount <= 0 ? 0 : (int)((long)remainingInc * moved / remainingCount);
        AddCount(targetCounts, itemId, moved);
        AddCount(targetIncs, itemId, movedInc);
        remainingCount -= moved;
        remainingInc -= movedInc;
    }

    /// <summary>
    /// 食物槽只保留一种矩阵；正在消化时，备用必须与当前件同种，二者均空才可换种。
    /// </summary>
    private static bool CanTakeFood(AdvancedFractionatorState state, int itemId) {
        if (!IsFoodItem(itemId) || state.DigestingEnergy > 0d && state.DigestingItemId != itemId) {
            return false;
        }
        foreach (KeyValuePair<int, int> pair in state.Foods) {
            if (pair.Value > 0 && pair.Key != itemId) {
                return false;
            }
        }
        return true;
    }

    private static bool IsFoodItem(int itemId) => FE.Logic.Items.MatrixNutrition.IsFood(itemId);

    /// <summary>献祭、主料增产剂加速及当前食物共同提高成功率；不改变主料流动速度。</summary>
    /// <param name="recipe">当前生产配方。</param>
    /// <param name="sacrificeBoost">本塔的相对成功率增益。</param>
    /// <param name="state">调用方持有锁的实例；目录提示无实例时只计全局献祭。</param>
    /// <returns>不超过1的成功概率。</returns>
    public static float GetSuccessProbability(WorldviewRecipe recipe, float sacrificeBoost,
        AdvancedFractionatorState state = null) {
        float multiplier = 1f;
        if (state != null) {
            int minInc = 10;
            bool hasMain = false;
            foreach (WorldviewRecipeInput input in recipe.InputArray) {
                if (input.ConsumeProbability < 0.9999f) { continue; }
                int count = GetCount(state.Inputs, input.ItemId);
                int avgInc = count > 0 ? GetCount(state.InputInc, input.ItemId) / count : 0;
                minInc = Math.Min(minInc, Math.Max(0, avgInc));
                hasMain = true;
            }
            multiplier = GetFoodSuccessMultiplier(state)
                * (1f + (hasMain ? (float)Cargo.accTableMilli[minInc] : 0f));
        }
        return Math.Min(1f, recipe.CycleSuccessProbability * (1f + sacrificeBoost) * multiplier);
    }

    /// <summary>读取成功轮的输入消耗概率；矿物科技只增加产量，不减少原料或催化消耗。</summary>
    /// <param name="input">当前配方输入。</param>
    /// <param name="buildingId">塔体物品ID。</param>
    /// <returns>配方定义的消耗概率，主料为1。</returns>
    public static float GetInputConsumeProbability(WorldviewRecipeInput input, int buildingId) =>
        Math.Max(0f, input.ConsumeProbability);

    private static int SettleRounds(ref uint seed, AdvancedFractionatorState state, WorldviewRecipe recipe,
        int rounds, int buildingId, float sacrificeBoost, int[] productRegister, int[] consumeRegister) {
        float successProbability = GetSuccessProbability(recipe, sacrificeBoost, state);
        int successCount = WorldviewRecipe.RollExpected(ref seed, rounds * successProbability);
        successCount = Math.Min(successCount, rounds);
        // 先限制可支付的成功轮，再统一扣料和产出；未支付部分保留为失败回流。
        foreach (WorldviewRecipeInput input in recipe.InputArray) {
            if (input.ConsumeProbability >= 0.9999f) { continue; }
            double perSuccess = input.Count * (double)GetInputConsumeProbability(input, buildingId);
            if (perSuccess <= 0d) { continue; }
            int stock = GetCount(state.Inputs, input.ItemId);
            successCount = (int)Math.Min(successCount, Math.Floor(stock / perSuccess));
        }
        // 科技可让一批产物超过旧缓存边界；扣料前只按可保存的整数范围限制成功数。
        foreach (WorldviewRecipeOutput output in recipe.ProductArray) {
            double perSuccess = GetOutputPerSuccess(recipe, output);
            if (perSuccess <= 0d) { continue; }
            int room = Math.Max(0, WorldviewRecipe.MaximumProductCount - GetCount(state.Products, output.ItemId));
            successCount = (int)Math.Min(successCount, Math.Floor(room / perSuccess));
        }
        int failedCount = rounds - successCount;
        int consumedMain = 0;
        List<(int ItemId, int Count)> pendingRegister = state.PendingRegisterBuffer;
        pendingRegister.Clear();

        foreach (WorldviewRecipeInput input in recipe.InputArray) {
            if (input.ConsumeProbability >= 0.9999f) {
                int removed = rounds * input.Count;
                int removedInc = TakeInput(state, input.ItemId, removed);
                AddCount(state.InputFlowCounts, input.ItemId, removed);
                int failedOutput = failedCount * input.Count;
                if (failedOutput > 0) {
                    AddCount(state.FlowOutputs, input.ItemId, failedOutput);
                    AddCount(state.FlowOutputInc, input.ItemId,
                        removed <= 0 ? 0 : (int)((long)removedInc * failedOutput / removed));
                }
                int consumed = successCount * input.Count;
                consumedMain += consumed;
                if (consumed > 0) {
                    pendingRegister.Add((input.ItemId, consumed));
                    AbilityTasks.RecordMaterialUse(input.ItemId, consumed);
                }
            } else {
                float probability = GetInputConsumeProbability(input, buildingId);
                int consumed = WorldviewRecipe.RollExpected(ref seed,
                    successCount * (double)input.Count * Math.Max(0f, probability));
                consumed = Math.Min(consumed, GetCount(state.Inputs, input.ItemId));
                if (consumed > 0) {
                    TakeInput(state, input.ItemId, consumed);
                    pendingRegister.Add((input.ItemId, consumed));
                    AbilityTasks.RecordMaterialUse(input.ItemId, consumed);
                }
            }
        }
        if (pendingRegister.Count > 0) {
            lock (consumeRegister) {
                for (int i = 0; i < pendingRegister.Count; i++) {
                    var entry = pendingRegister[i];
                    consumeRegister[entry.ItemId] += entry.Count;
                }
            }
            pendingRegister.Clear();
        }

        ConsumeFoodEnergy(state, consumedMain, consumeRegister);
        if (successCount <= 0) {
            return 0;
        }

        string abilityKey = recipe.Kind switch {
            WorldviewRecipeKind.Replacement => "Conversion",
            WorldviewRecipeKind.TowerCultivation => "Cultivation",
            WorldviewRecipeKind.EmbryoBreeding => "Breeding",
            _ => null,
        };
        if (abilityKey != null) {
            AbilityTasks.Record(abilityKey, successCount);
        }
        if (recipe.Kind == WorldviewRecipeKind.Replacement) {
            // 每次成功独立抽一个候选；先在行星锁外完成抽选与状态写入，再一次性批量登记统计。
            for (int i = 0; i < successCount; i++) {
                WorldviewRecipeOutput output = recipe.SelectOutput(ref seed);
                int count = WorldviewRecipe.RollExpected(ref seed, recipe.GetOutputPerSuccess(output));
                if (count <= 0) { continue; }
                AddCount(state.Products, output.ItemId, count);
                pendingRegister.Add((output.ItemId, count));
            }
            if (pendingRegister.Count > 0) {
                lock (productRegister) {
                    for (int i = 0; i < pendingRegister.Count; i++) {
                        var entry = pendingRegister[i];
                        productRegister[entry.ItemId] += entry.Count;
                    }
                }
                pendingRegister.Clear();
            }
            return successCount;
        }
        foreach (WorldviewRecipeOutput output in recipe.ProductArray) {
            float outputPerSuccess = GetOutputPerSuccess(recipe, output);
            int outputCount = WorldviewRecipe.RollExpected(ref seed, successCount * (double)outputPerSuccess);
            if (outputCount <= 0) {
                continue;
            }
            AddCount(state.Products, output.ItemId, outputCount);
            pendingRegister.Add((output.ItemId, outputCount));
            if (FractionatorTowerCatalog.IsAdvancedTower(output.ItemId)) {
                ResearchManager.NotifyAdvancedTowerObtained(output.ItemId);
            }
        }
        if (pendingRegister.Count > 0) {
            lock (productRegister) {
                for (int i = 0; i < pendingRegister.Count; i++) {
                    var entry = pendingRegister[i];
                    productRegister[entry.ItemId] += entry.Count;
                }
            }
            pendingRegister.Clear();
        }
        return successCount;
    }

    /// <summary>将一条当前满堆叠传送带按配方平均消耗配比分摊，食物不计入配方输入。</summary>
    /// <remarks>主料权重为每轮件数；辅料和催化剂权重乘当前生效的消耗概率，不再乘成功率。</remarks>
    /// <param name="recipe">当前配方。</param>
    /// <param name="input">需要分摊速率的配方输入。</param>
    /// <param name="buildingId">塔型标识，保留与窗口调用一致的接口。</param>
    /// <returns>该材料的满带基准件数/秒；无有效消耗时为0。</returns>
    public static double GetInputFullBeltRate(WorldviewRecipe recipe, WorldviewRecipeInput input, int buildingId) {
        if (recipe == null || input == null) { return 0d; }
        double totalWeight = 0d;
        foreach (WorldviewRecipeInput material in recipe.InputArray) {
            totalWeight += material.Count * (double)GetInputConsumeProbability(material, buildingId);
        }
        if (totalWeight <= 0d) { return 0d; }
        double weight = input.Count * (double)GetInputConsumeProbability(input, buildingId);
        return MaxBeltSpeed * StackingManager.CurrentMaxStack * weight / totalWeight;
    }

    /// <summary>按真实消耗比例扣减货物堆数及增产点，保留余料的平均堆叠。</summary>
    /// <param name="state">当前实例。</param>
    /// <param name="itemId">被消耗的输入。</param>
    /// <param name="count">取出件数。</param>
    /// <returns>取出的增产点。</returns>
    private static int TakeInput(AdvancedFractionatorState state, int itemId, int count) {
        if (!state.Inputs.TryGetValue(itemId, out int before) || before <= 0 || count <= 0) {
            return 0;
        }
        int taken = Math.Min(before, count);
        int remaining = before - taken;
        int inc = 0;
        if (state.InputInc.TryGetValue(itemId, out int totalInc) && totalInc > 0) {
            inc = (int)((long)totalInc * taken / before);
            int remainingInc = totalInc - inc;
            if (remainingInc <= 0) { state.InputInc.Remove(itemId); }
            else { state.InputInc[itemId] = remainingInc; }
        }
        if (remaining <= 0) {
            state.Inputs.Remove(itemId);
            state.InputProgress.Remove(itemId);
            state.InputCargo.Remove(itemId);
        } else {
            state.Inputs[itemId] = remaining;
            if (state.InputProgress.TryGetValue(itemId, out double progress)) {
                state.InputProgress[itemId] = Math.Min(remaining, Math.Max(0d, progress - taken));
            }
            if (state.InputCargo.TryGetValue(itemId, out double cargo)) {
                state.InputCargo[itemId] = cargo * remaining / before;
            }
        }
        return inc;
    }

    private static int GetAvailableRounds(AdvancedFractionatorState state, WorldviewRecipe recipe) {
        int rounds = int.MaxValue;
        foreach (WorldviewRecipeInput input in recipe.InputArray) {
            int count = GetCount(state.Inputs, input.ItemId);
            if (input.ConsumeProbability >= 0.9999f) {
                rounds = Math.Min(rounds, count / input.Count);
            } else if (count < input.Count) {
                return 0;
            }
        }
        return rounds == int.MaxValue ? 0 : Math.Max(0, rounds);
    }

    /// <summary>在本帧结算前检查主料流动输出当前量（产物阈值已由调用方复用 passthrough 校验）。</summary>
    private static bool CanProcessFlowOutputs(AdvancedFractionatorState state, WorldviewRecipe recipe) {
        if (state.FlowOutputs.Count == 0) { return true; }
        foreach (WorldviewRecipeInput input in recipe.InputArray) {
            if (input.ConsumeProbability >= 0.9999f && GetCount(state.FlowOutputs, input.ItemId) >= OutputCapacity) {
                return false;
            }
        }
        return true;
    }

    /// <summary>判断当前配方是否有产物达到阈值；与反应停止及输入直通共用。</summary>
    /// <param name="state">调用方已持有实例锁的缓存。</param>
    /// <param name="recipe">当前生产配方。</param>
    /// <returns>任一产物达到或超过阈值时为true。</returns>
    private static bool HasBlockedProduct(AdvancedFractionatorState state, WorldviewRecipe recipe) {
        if (state.Products.Count == 0) { return false; }
        foreach (WorldviewRecipeOutput output in recipe.ProductArray) {
            if (GetCount(state.Products, output.ItemId) >= OutputCapacity) { return true; }
        }
        return false;
    }

    private static bool TryOutput(AdvancedFractionatorState state, WorldviewRecipe recipe,
        CargoTraffic cargoTraffic, int beltId) {
        if (state.FlowOutputCredit + 1e-9d < 1d) { return false; }
        int stackLimit = Math.Max(1, StackingManager.CurrentMaxStack);
        bool requireFullStack = state.RequireFullStackOutput;
        bool sent = TryOutputNonTarget(state.FlowOutputs, state.FlowOutputInc, recipe, currentInput: true,
                        cargoTraffic, beltId, stackLimit, requireFullStack)
                    || TryOutputCurrentFlow(state, recipe, cargoTraffic, beltId, stackLimit, requireFullStack);
        if (sent) {
            state.FlowOutputCredit = Math.Max(0d, state.FlowOutputCredit - 1d);
            state.CirculationIntakePending = false;
        }
        return sent;
    }

    private static bool TryOutputCurrentFlow(AdvancedFractionatorState state, WorldviewRecipe recipe,
        CargoTraffic cargoTraffic, int beltId, int stackLimit, bool requireFullStack) {
        if (recipe == null || recipe.InputArray.Length == 0) {
            return false;
        }
        int inputCount = recipe.InputArray.Length;
        int startIndex = state.FlowOutputCursor % inputCount;
        for (int offset = 0; offset < inputCount; offset++) {
            int index = (startIndex + offset) % inputCount;
            int itemId = recipe.InputArray[index].ItemId;
            if (!TryOutputItem(state.FlowOutputs, state.FlowOutputInc, itemId,
                    cargoTraffic, beltId, stackLimit, requireFullStack)) {
                continue;
            }
            state.FlowOutputCursor = (index + 1) % inputCount;
            return true;
        }
        return false;
    }

    private static bool TryOutputProducts(AdvancedFractionatorState state, WorldviewRecipe recipe,
        CargoTraffic cargoTraffic, int beltId, int stackLimit) {
        bool requireFullStack = state.RequireFullStackOutput;
        if (TryOutputNonTarget(state.Products, state.ProductInc, recipe, currentInput: false,
                cargoTraffic, beltId, stackLimit, requireFullStack)) {
            return true;
        }
        if (recipe == null || recipe.ProductArray.Length == 0 || state.Products.Count == 0) {
            return false;
        }

        int minimumCount = requireFullStack ? stackLimit : 1;
        int totalWeight = 0;
        foreach (WorldviewRecipeOutput output in recipe.ProductArray) {
            int count = GetCount(state.Products, output.ItemId);
            if (count < minimumCount) {
                continue;
            }
            totalWeight += (count + stackLimit - 1) / stackLimit;
        }
        if (totalWeight <= 0) {
            return false;
        }

        int ticket = state.OutputCursor % totalWeight;
        int selectedItemId = 0;
        foreach (WorldviewRecipeOutput output in recipe.ProductArray) {
            int count = GetCount(state.Products, output.ItemId);
            if (count < minimumCount) {
                continue;
            }
            int itemWeight = (count + stackLimit - 1) / stackLimit;
            if (ticket < itemWeight) {
                selectedItemId = output.ItemId;
                break;
            }
            ticket -= itemWeight;
        }
        if (selectedItemId <= 0 || !TryOutputItem(state.Products, state.ProductInc, selectedItemId,
                cargoTraffic, beltId, stackLimit, requireFullStack)) {
            return false;
        }
        state.OutputCursor = state.OutputCursor == int.MaxValue ? 0 : state.OutputCursor + 1;
        return true;
    }

    private static bool TryOutputNonTarget(Dictionary<int, int> counts, Dictionary<int, int> incs,
        WorldviewRecipe recipe, bool currentInput, CargoTraffic cargoTraffic, int beltId, int stackLimit,
        bool requireFullStack) {
        int minimumCount = requireFullStack ? stackLimit : 1;
        int selectedItemId = 0;
        foreach (KeyValuePair<int, int> pair in counts) {
            bool belongsToCurrentRecipe = recipe != null && (currentInput
                ? recipe.ContainsInput(pair.Key)
                : recipe.ContainsProduct(pair.Key));
            if (!belongsToCurrentRecipe && pair.Value >= minimumCount) {
                selectedItemId = pair.Key;
                break;
            }
        }
        return selectedItemId > 0
               && TryOutputItem(counts, incs, selectedItemId,
                   cargoTraffic, beltId, stackLimit, requireFullStack);
    }

    /// <summary>按塔的设置发送整堆或现有库存，并按实际出货件数分配增产点。</summary>
    private static bool TryOutputItem(Dictionary<int, int> counts, Dictionary<int, int> incs,
        int itemId, CargoTraffic cargoTraffic, int beltId, int stackLimit, bool requireFullStack) {
        int count = GetCount(counts, itemId);
        if (count < (requireFullStack ? stackLimit : 1)) {
            return false;
        }
        int outputCount = Math.Min(count, stackLimit);
        int outputInc = (int)((long)GetCount(incs, itemId) * outputCount / count);
        if (!cargoTraffic.TryInsertItemAtHead(
                beltId, itemId, (byte)outputCount, (byte)Math.Min(byte.MaxValue, outputInc))) {
            return false;
        }
        AddCount(counts, itemId, -outputCount);
        AddCount(incs, itemId, -outputInc);
        return true;
    }

    private static float GetDurabilityEfficiency(PlanetFactory factory, int entityId,
        AdvancedFractionatorState state) {
        if (state.DigestingEnergy > 0d) {
            return 1f;
        }
        if (GrowthTechnologyManager.HibernationProtection) { return 0f; }
        int combatStatId = factory.entityPool[entityId].combatStatId;
        CombatStat[] buffer = factory.skillSystem?.combatStats?.buffer;
        if (buffer == null || combatStatId <= 0 || combatStatId >= buffer.Length) {
            return 1f;
        }
        // 每帧从当前战斗池读耐久，扩容时本次访问仍使用同一个数组。
        ref CombatStat combatStat = ref buffer[combatStatId];
        int hpMax = combatStat.hpMax;
        return combatStat.id != combatStatId || hpMax <= 0 ? 1f : Mathf.Clamp01(combatStat.hp / (float)hpMax);
    }

    private static void ApplyDigestionDurability(PlanetFactory factory, int entityId,
        AdvancedFractionatorState state) {
        var skillSystem = factory.skillSystem;
        var combatStats = skillSystem?.combatStats;
        if (combatStats == null) {
            return;
        }
        int combatStatId = factory.entityPool[entityId].combatStatId;
        if (combatStatId > 0) {
            // 原型已将 HpRecover 设为 0；先无锁检查非零，避免每帧 60Hz 争抢全星系共享 combatStats 锁。
            CombatStat[] buffer = combatStats.buffer;
            if (buffer != null && combatStatId < buffer.Length && buffer[combatStatId].hpRecover != 0) {
                lock (combatStats) {
                    combatStatId = factory.entityPool[entityId].combatStatId;
                    if (combatStatId > 0 && combatStatId < combatStats.buffer.Length) {
                        combatStats.buffer[combatStatId].hpRecover = 0;
                    }
                }
            }
        }
        if (GameMain.gameTick % 60L != 0L) {
            return;
        }

        bool hasReserve = SumCounts(state.Foods) > 0;
        bool losingDurability = state.DigestingEnergy <= 0d && !hasReserve;
        bool recovering = state.DigestingEnergy > 0d && GetCount(state.Foods, state.DigestingItemId) > 0;
        if (losingDurability && GrowthTechnologyManager.HibernationProtection) { return; }
        if (!losingDurability && !recovering) { return; }
        if (!losingDurability && combatStatId <= 0) {
            return;
        }

        SkillTarget target = new() {
            type = ETargetType.Entity,
            id = entityId,
            astroId = factory.planetId,
        };

        // _fractionator_parallel 多线程同时触发断粮扣血时，GetCombatStat 可能扩容 DataPool<CombatStat>，须加锁串行化。
        lock (combatStats) {
            combatStatId = factory.entityPool[entityId].combatStatId;
            if (combatStatId <= 0) {
                skillSystem.GetCombatStat(ref target);
                combatStatId = factory.entityPool[entityId].combatStatId;
            }
            if (combatStatId <= 0 || combatStatId >= combatStats.buffer.Length) {
                return;
            }
            ref CombatStat combatStat = ref combatStats.buffer[combatStatId];
            // 累计差额让任意连续 360 次扣血之和恰为 hpMax；周期取模也避免长期存档乘法溢出。
            long second = GameMain.gameTick / 60L % StarvationSecondsToDestroy;
            int change = losingDurability
                ? -(int)((long)combatStat.hpMax * (second + 1) / StarvationSecondsToDestroy
                         - (long)combatStat.hpMax * second / StarvationSecondsToDestroy)
                : Math.Max(1, Mathf.CeilToInt(combatStat.hpMax * 0.005f));
            combatStat.hpRecover = 0;
            combatStat.hp = Math.Max(0, Math.Min(combatStat.hpMax, combatStat.hp + change));
        }
    }

    private static void MirrorVanillaFields(ref FractionatorComponent fractionator,
        AdvancedFractionatorState state, WorldviewRecipe recipe, SignData[] signPool, int entityId, int buildingId) {
        int inputItemId = recipe?.PrimaryInputId ?? 0;
        int productItemId = recipe?.PrimaryProductId ?? 0;
        double progress = recipe == null ? 0d : 1d;
        if (recipe != null) {
            foreach (WorldviewRecipeInput input in recipe.InputArray) {
                if (input.ConsumeProbability < 0.9999f) { continue; }
                state.InputProgress.TryGetValue(input.ItemId, out double inputProgress);
                progress = Math.Min(progress, inputProgress / input.Count);
            }
        }
        fractionator.progress = (int)(progress * ProgressPerRound);
        fractionator.fluidId = inputItemId;
        fractionator.fluidInputCount = inputItemId > 0 ? GetCount(state.Inputs, inputItemId) : 0;
        fractionator.fluidInputInc = inputItemId > 0 ? GetCount(state.InputInc, inputItemId) : 0;
        fractionator.fluidInputCargoCount = inputItemId > 0 && state.InputCargo.TryGetValue(inputItemId, out double cargo) ? (float)cargo : 0f;
        fractionator.fluidInputMax = InputCapacity;
        fractionator.fluidOutputCount = state.FlowOutputs.Count > 0 ? SumCounts(state.FlowOutputs) : 0;
        fractionator.fluidOutputInc = state.FlowOutputInc.Count > 0 ? SumCounts(state.FlowOutputInc) : 0;
        fractionator.productId = productItemId;
        fractionator.productOutputCount = productItemId > 0 ? GetCount(state.Products, productItemId) : 0;
        fractionator.productOutputMax = GetProductCapacity(recipe,
            recipe != null && recipe.ProductArray.Length > 0 ? recipe.ProductArray[0] : null);
        fractionator.produceProb = recipe == null
            ? 0f
            : GetSuccessProbability(recipe, ResearchManager.GetAdvancedTowerSacrificeBoost(buildingId), state);
        if (entityId > 0 && entityId < signPool.Length) {
            int recipeId = recipe == null ? 0 : AdvancedRecipeCatalog.GetProtoId(recipe.PersistentId);
            signPool[entityId].iconId0 = (uint)recipeId;
            signPool[entityId].iconType = recipeId > 0 ? 2U : 0U;
        }
    }

    /// <summary>结算与窗口共用配方的成功轮产量，包括矿物利用、有限特质和置换回收。</summary>
    public static float GetOutputPerSuccess(WorldviewRecipe recipe, WorldviewRecipeOutput output) =>
        recipe.GetOutputPerSuccess(output);

    /// <summary>读取每种产物的停止阈值，完整本批产量可超过此值。</summary>
    /// <param name="recipe">窗口当前配方；保留调用接口，阈值不取决于配方。</param>
    /// <param name="output">窗口当前产物；所有产物使用相同阈值。</param>
    /// <returns>5乘当前集装层数，单位为件。</returns>
    public static int GetProductCapacity(WorldviewRecipe recipe, WorldviewRecipeOutput output) => OutputCapacity;

    private static void RemoveNonFoodEntries(Dictionary<int, int> foods, Dictionary<int, int> foodInc) {
        foreach (int itemId in foods.Keys.Where(itemId => !IsFoodItem(itemId)).ToArray()) {
            foods.Remove(itemId);
            foodInc.Remove(itemId);
        }
    }

    private static void ReturnDictionary(Player player, Dictionary<int, int> counts,
        Dictionary<int, int> incs) {
        if (player == null) {
            return;
        }
        foreach (KeyValuePair<int, int> pair in counts) {
            int itemId = pair.Key;
            int count = pair.Value;
            if (count <= 0) {
                continue;
            }
            int returned = player.TryAddItemToPackage(
                itemId, count, incs == null ? 0 : GetCount(incs, itemId), throwTrash: true);
            if (returned > 0 && ReferenceEquals(player, GameMain.mainPlayer)) {
                UIItemup.Up(itemId, returned);
            }
        }
    }

    private static int TakeCount(Dictionary<int, int> counts, Dictionary<int, int> incs,
        int itemId, int requested) {
        int current = GetCount(counts, itemId);
        int taken = Math.Min(Math.Max(0, requested), current);
        int currentInc = GetCount(incs, itemId);
        int takenInc = current <= 0 ? 0 : (int)((long)currentInc * taken / current);
        AddCount(counts, itemId, -taken);
        AddCount(incs, itemId, -takenInc);
        return takenInc;
    }

    /// <summary>直接枚举具体字典汇总件数，避免每帧经 LINQ 接口枚举产生装箱。</summary>
    /// <param name="counts">已持有实例锁的数量或增产点字典。</param>
    /// <returns>各物品数量之和，保留原求和的溢出检查。</returns>
    private static int SumCounts(Dictionary<int, int> counts) {
        int total = 0;
        foreach (KeyValuePair<int, int> pair in counts) {
            total = checked(total + pair.Value);
        }
        return total;
    }

    private static int GetCount(Dictionary<int, int> dictionary, int itemId) =>
        dictionary != null && dictionary.TryGetValue(itemId, out int count) ? count : 0;

    private static void AddCount(Dictionary<int, int> dictionary, int itemId, int delta) {
        if (dictionary == null || itemId <= 0 || delta == 0) {
            return;
        }
        long value = (long)GetCount(dictionary, itemId) + delta;
        int normalized = (int)Math.Max(0L, Math.Min(int.MaxValue, value));
        if (normalized == 0) {
            dictionary.Remove(itemId);
        } else {
            dictionary[itemId] = normalized;
        }
    }

    private static void ReadDictionary(BinaryReader reader, Dictionary<int, int> dictionary, int maximumValue) {
        dictionary.Clear();
        int count = reader.ReadInt32();
        if (count < 0 || count > MaximumDictionaryEntryCount) {
            throw new InvalidDataException($"Invalid advanced fractionator dictionary size: {count}");
        }
        for (int i = 0; i < count; i++) {
            int itemId = reader.ReadInt32();
            int itemCount = reader.ReadInt32();
            if (itemId > 0 && itemId < 12000 && itemCount > 0) {
                dictionary[itemId] = Math.Min(maximumValue, itemCount);
            }
        }
    }

    private static void ClampIncDictionary(Dictionary<int, int> incs, Dictionary<int, int> counts) {
        foreach (int itemId in incs.Keys.ToArray()) {
            int maximumInc = GetCount(counts, itemId) * 10;
            if (maximumInc <= 0) {
                incs.Remove(itemId);
            } else {
                incs[itemId] = Math.Min(incs[itemId], maximumInc);
            }
        }
    }

    private static void WriteDictionary(BinaryWriter writer, Dictionary<int, int> dictionary) {
        writer.WriteList(dictionary.OrderBy(pair => pair.Key).ToArray(), (item, pair) => {
            item.Write(pair.Key);
            item.Write(pair.Value);
        });
    }
}
