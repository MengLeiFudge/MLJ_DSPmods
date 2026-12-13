using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HarmonyLib;
using FE.Logic.Fractionation.Recipes;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 分馏塔扩展产物状态缓存、存档和同步逻辑。
/// </summary>
public static class FractionatorOutputState {
    /// <summary>
    /// 存储分馏塔所有产物。结构：
    /// (planetId, entityId) => List&lt;ProductOutputInfo&gt;
    /// </summary>
    public sealed class FractionatorExtraState {
        /// <summary>是否等待整堆后向传送带输出。</summary>
        public bool RequireFullStackOutput = true;
        /// <summary>
        /// 保存该分馏塔当前累计的扩展产物列表。
        /// </summary>
        public readonly List<ProductOutputInfo> Products = [];
        /// <summary>
        /// 保存热路径复用的临时产物缓冲。
        /// </summary>
        public readonly ProductOutputBuffer ScratchOutputs = new();
        /// <summary>
        /// 保存当前扩展产物列表包含的产物类型标记。
        /// </summary>
        public byte CurrentOutputFlags;
        /// <summary>
        /// 保存当前运行时识别出的主产物物品 ID。
        /// </summary>
        public ProductOutputInfo PrimaryProduct;
        private bool cachedRecipeValid;
        private int cachedFluidId;
        private ERecipe cachedRecipeType;
        private BaseRecipe cachedRecipe;
        private bool runtimeSchemaValid;
        private int runtimeSchemaFluidId;
        private ERecipe runtimeSchemaRecipeType;
        private BaseRecipe runtimeSchemaRecipe;
        private int runtimeSchemaProductId;
        private int runtimeSchemaProductCount;
        private bool fullProductCacheValid;
        private int fullProductCacheThreshold;
        private bool fullProductCacheValue;
        private int availabilityCacheVersion = -1;
        private BaseRecipe availabilityCacheRecipe;
        private bool availabilityCacheValue;
        /// <summary>重建产物列表时在实例锁内复用的临时缓冲，避免饥饿传送带高频 LINQ 分配。</summary>
        internal readonly List<ProductOutputInfo> ScratchRetainedProducts = [];

        /// <summary>
        /// 按配方可用表版本号缓存当前配方是否可运行，避免基础塔每帧执行两次 HashSet 查找。
        /// </summary>
        public bool IsRecipeAvailable(BaseRecipe recipe) {
            if (recipe == null) {
                return false;
            }
            int version = RecipeAvailabilityStore.Version;
            if (availabilityCacheVersion == version && ReferenceEquals(availabilityCacheRecipe, recipe)) {
                return availabilityCacheValue;
            }
            bool available = RecipeAvailabilityStore.IsAvailable(recipe);
            availabilityCacheVersion = version;
            availabilityCacheRecipe = recipe;
            availabilityCacheValue = available;
            return available;
        }

        /// <summary>
        /// 按配方类型和输入物品读取分馏配方。
        /// </summary>
        public BaseRecipe GetRecipe(ERecipe recipeType, int fluidId) {
            if (cachedRecipeValid
                && cachedFluidId == fluidId
                && cachedRecipeType == recipeType) {
                return cachedRecipe;
            }

            cachedRecipeValid = true;
            cachedFluidId = fluidId;
            cachedRecipeType = recipeType;
            cachedRecipe = RecipeManager.GetRecipe<BaseRecipe>(recipeType, fluidId);
            return cachedRecipe;
        }

        /// <summary>
        /// 尝试读取分馏塔当前缓存的运行时输出架构。
        /// </summary>
        public bool TryGetRuntimeSchema(ERecipe recipeType, int fluidId, BaseRecipe recipe, int productId,
            out ProductOutputInfo primaryProduct) {

            primaryProduct = null;
            if (!runtimeSchemaValid
                || runtimeSchemaFluidId != fluidId
                || runtimeSchemaRecipeType != recipeType
                || !ReferenceEquals(runtimeSchemaRecipe, recipe)
                || runtimeSchemaProductId != productId
                || runtimeSchemaProductCount != Products.Count) {
                return false;
            }
            if (runtimeSchemaProductCount <= 0) {
                return true;
            }
            if (PrimaryProduct == null || PrimaryProduct.itemId != productId) {
                return false;
            }

            primaryProduct = PrimaryProduct;
            return true;
        }

        /// <summary>
        /// 记录分馏塔当前运行时输出架构。
        /// </summary>
        public void MarkRuntimeSchema(ERecipe recipeType, int fluidId, BaseRecipe recipe, int productId,
            ProductOutputInfo primaryProduct) {

            runtimeSchemaValid = true;
            runtimeSchemaFluidId = fluidId;
            runtimeSchemaRecipeType = recipeType;
            runtimeSchemaRecipe = recipe;
            runtimeSchemaProductId = productId;
            runtimeSchemaProductCount = Products.Count;
            PrimaryProduct = primaryProduct;
        }

        /// <summary>
        /// 清除分馏塔运行时输出架构缓存。
        /// </summary>
        public void ClearRuntimeSchema() {
            runtimeSchemaValid = false;
            runtimeSchemaFluidId = 0;
            runtimeSchemaRecipeType = default;
            runtimeSchemaRecipe = null;
            runtimeSchemaProductId = 0;
            runtimeSchemaProductCount = 0;
            PrimaryProduct = null;
        }

        /// <summary>
        /// 判断分馏塔扩展产物缓存是否已有足够输出。
        /// </summary>
        public bool HasFullProduct(int countThreshold, bool forceRefresh = false) {
            if (!forceRefresh
                && fullProductCacheValid
                && fullProductCacheThreshold == countThreshold) {
                return fullProductCacheValue;
            }

            bool hasFullProduct = false;
            foreach (ProductOutputInfo product in Products) {
                if (product.count >= countThreshold) {
                    hasFullProduct = true;
                    break;
                }
            }

            fullProductCacheValid = true;
            fullProductCacheThreshold = countThreshold;
            fullProductCacheValue = hasFullProduct;
            return hasFullProduct;
        }

        /// <summary>
        /// 标记扩展产物满载缓存失效。
        /// </summary>
        public void InvalidateFullProductCache() {
            fullProductCacheValid = false;
        }

        /// <summary>
        /// 记录扩展产物已达到指定输出阈值。
        /// </summary>
        public void MarkFullProductCache(int countThreshold) {
            fullProductCacheValid = true;
            fullProductCacheThreshold = countThreshold;
            fullProductCacheValue = true;
        }
    }

    private static readonly ConcurrentDictionary<(int, int), FractionatorExtraState> outputDic = [];

    /// <summary>
    /// 单个星球的分馏塔扩展状态数组和版本号。
    /// </summary>
    private sealed class FractionatorExtraStateArray(int length) {
        /// <summary>
        /// 保存该星球分馏塔扩展状态的同步锁。
        /// </summary>
        public readonly object SyncRoot = new();
        /// <summary>
        /// 保存该星球按分馏组件 ID（fractionator.id）索引的扩展状态，避免按 entityPool.Length 分配大体积 LOH 稀疏数组。
        /// </summary>
        public FractionatorExtraState[] States = new FractionatorExtraState[length];
        /// <summary>
        /// 保存该星球分馏塔扩展状态表的变更版本。
        /// </summary>
        public int Version;
    }

    private static readonly ConcurrentDictionary<int, FractionatorExtraStateArray> outputStateArraysByPlanet = [];
    private static int outputStateArrayGeneration;
    [ThreadStatic] private static int cachedOutputStatePlanetId;
    [ThreadStatic] private static int cachedOutputStateVersion;
    [ThreadStatic] private static int cachedOutputStateGeneration;
    [ThreadStatic] private static FractionatorExtraStateArray cachedOutputStateArray;

    private static FractionatorExtraState[] EnsureOutputStateArray(int planetId, int fractionatorId,
        PlanetFactory factory = null) {
        int generation = Volatile.Read(ref outputStateArrayGeneration);
        FractionatorExtraStateArray cachedArray = cachedOutputStateArray;
        if (cachedArray != null
            && cachedOutputStatePlanetId == planetId
            && cachedOutputStateVersion == cachedArray.Version
            && cachedOutputStateGeneration == generation
            && (uint)fractionatorId < (uint)cachedArray.States.Length) {
            return cachedArray.States;
        }

        int minLength = fractionatorId + 1;
        int poolLength = factory?.factorySystem?.fractionatorPool?.Length ?? 0;
        if (poolLength > minLength) {
            minLength = poolLength;
        }
        minLength = Math.Max(minLength, 64);

        FractionatorExtraStateArray stateArray =
            outputStateArraysByPlanet.GetOrAdd(planetId, _ => new FractionatorExtraStateArray(minLength));
        FractionatorExtraState[] states;
        int version;
        lock (stateArray.SyncRoot) {
            states = stateArray.States;
            if (states.Length <= fractionatorId) {
                int grown = Math.Max(minLength, Math.Max(64, states.Length * 2));
                Array.Resize(ref states, grown);
                stateArray.States = states;
                stateArray.Version++;
            }
            version = stateArray.Version;
        }

        cachedOutputStatePlanetId = planetId;
        cachedOutputStateVersion = version;
        cachedOutputStateGeneration = generation;
        cachedOutputStateArray = stateArray;
        return states;
    }

    private static void ClearAllPlanetArrays() {
        foreach (FractionatorExtraStateArray stateArray in outputStateArraysByPlanet.Values) {
            lock (stateArray.SyncRoot) {
                stateArray.States = [];
                stateArray.Version++;
            }
        }
        outputStateArraysByPlanet.Clear();
        Interlocked.Increment(ref outputStateArrayGeneration);
        cachedOutputStatePlanetId = 0;
        cachedOutputStateVersion = 0;
        cachedOutputStateGeneration = 0;
        cachedOutputStateArray = null;
    }

    /// <summary>
    /// 读取分馏塔扩展输出状态。
    /// </summary>
    public static void OutputExtendImport(BinaryReader r) {
        OutputExtendIntoOtherSave();
        r.ReadList(item => {
            (int Planet, int Entity) key = default;
            FractionatorExtraState state = new();
            item.ReadBlocks(
                ("Identity", field => key = (field.ReadInt32(), field.ReadInt32())),
                ("RequireFullStack", field => state.RequireFullStackOutput = field.ReadBoolean()),
                ("Products", field => field.ReadList(product => {
                    bool main = false; int id = 0, count = 0;
                    product.ReadBlocks(
                        ("Main", value => main = value.ReadBoolean()),
                        ("Item", value => id = value.ReadInt32()),
                        ("Count", value => count = value.ReadInt32())
                    );
                    if (count > 0 && LDB.items.Exist(id)) { state.Products.Add(new(main, id, count)); }
                }, 12000))
            );
            if (key.Planet <= 0 || key.Entity <= 0 || key.Entity == int.MaxValue) { return; }
            outputDic[key] = state;
        });
    }

    public static void OutputExtendImportLegacy(BinaryReader r) {
        outputDic.Clear();
        ClearAllPlanetArrays();
        int fractionatorNum = r.ReadInt32();
        for (int i = 0; i < fractionatorNum; i++) {
            int planetId = r.ReadInt32();
            int entityId = r.ReadInt32();
            FractionatorExtraState state = new();
            int outputKinds = r.ReadInt32();
            for (int j = 0; j < outputKinds; j++) {
                bool isMainOutput = r.ReadBoolean();
                int outputId = r.ReadInt32();
                int outputCount = r.ReadInt32();
                if (!LDB.items.Exist(outputId)) {
                    continue;
                }
                state.Products.Add(new(isMainOutput, outputId, outputCount));
            }
            outputDic.TryAdd((planetId, entityId), state);
        }
    }

    /// <summary>
    /// 写入有产物或关闭满堆输出的基础塔状态，在实例锁内获取一致快照。
    /// </summary>
    public static void OutputExtendExport(BinaryWriter w) {
        List<((int Planet, int Entity) Key, List<ProductOutputInfo> Products, bool RequireFullStack)> entries = [];
        foreach (var pair in outputDic.OrderBy(pair => pair.Key.Item1).ThenBy(pair => pair.Key.Item2)) {
            List<ProductOutputInfo> snapshot = null;
            lock (pair.Value) {
                foreach (ProductOutputInfo output in pair.Value.Products) {
                    if (output.count <= 0) {
                        continue;
                    }
                    snapshot ??= [];
                    snapshot.Add(new ProductOutputInfo(output.isMainOutput, output.itemId, output.count));
                }
                if (snapshot != null || !pair.Value.RequireFullStackOutput) {
                    entries.Add((pair.Key, snapshot ?? [], pair.Value.RequireFullStackOutput));
                }
            }
        }

        w.WriteList(entries, (item, entry) => item.WriteBlocks(
            ("Identity", field => { field.Write(entry.Key.Planet); field.Write(entry.Key.Entity); }),
            ("RequireFullStack", field => field.Write(entry.RequireFullStack)),
            ("Products", field => field.WriteList(entry.Products, (product, output) => product.WriteBlocks(
                ("Main", value => value.Write(output.isMainOutput)),
                ("Item", value => value.Write(output.itemId)),
                ("Count", value => value.Write(output.count))
            )))
        ));
    }

    /// <summary>为中途加入的玩家写出关闭满堆输出的基础塔身份。</summary>
    public static void ExportNonDefaultFullStackFlags(BinaryWriter w) {
        List<(int Planet, int Entity)> disabled = [];
        foreach (var pair in outputDic) {
            lock (pair.Value) {
                if (!pair.Value.RequireFullStackOutput) { disabled.Add(pair.Key); }
            }
        }
        disabled.Sort();
        w.WriteList(disabled, static (item, key) => {
            item.Write(key.Planet);
            item.Write(key.Entity);
        });
    }

    /// <summary>用主机快照覆盖基础塔满堆开关，保留现有产物缓存。</summary>
    public static void ImportNonDefaultFullStackFlags(BinaryReader r) {
        foreach (FractionatorExtraState state in outputDic.Values) {
            lock (state) { state.RequireFullStackOutput = true; }
        }
        r.ReadList(item => {
            var key = (Planet: item.ReadInt32(), Entity: item.ReadInt32());
            if (key.Planet <= 0 || key.Entity <= 0 || key.Entity == int.MaxValue) { return; }
            // 工厂可以尚未加载，后续由运行器按同一实体身份取到开关。
            FractionatorExtraState state = outputDic.GetOrAdd(key, static _ => new FractionatorExtraState());
            lock (state) { state.RequireFullStackOutput = false; }
        });
    }

    /// <summary>
    /// 重置分馏塔扩展输出状态。
    /// </summary>
    public static void OutputExtendIntoOtherSave() {
        outputDic.Clear();
        ClearAllPlanetArrays();
    }

    /// <summary>
    /// 读取指定分馏塔当前可显示的产物列表。
    /// </summary>
    /// <param name="fractionator">基础分馏塔组件。</param>
    /// <param name="factory">组件所属星球工厂。</param>
    /// <returns>该塔唯一的可变扩展产物缓存。</returns>
    public static List<ProductOutputInfo> GetProducts(this FractionatorComponent fractionator,
        PlanetFactory factory) {
        return GetExtraState(in fractionator, factory).Products;
    }

    /// <summary>
    /// 尝试读取已存在的分馏塔扩展运行状态（不创建新实例）。
    /// </summary>
    public static bool TryGetExtraState(PlanetFactory factory, int entityId, out FractionatorExtraState state) {
        state = null;
        if (factory == null || entityId <= 0) {
            return false;
        }
        return outputDic.TryGetValue((factory.planetId, entityId), out state) && state != null;
    }

    /// <summary>
    /// 读取或创建指定分馏塔的扩展运行状态（兼容既有扩展调用）。
    /// </summary>
    public static FractionatorExtraState GetExtraState(this FractionatorComponent fractionator,
        PlanetFactory factory) => GetExtraState(in fractionator, factory);

    /// <summary>
    /// 按只读引用读取或创建分馏塔扩展运行状态，避免热路径复制 120 字节结构体，并按 fractionator.id 索引行星数组。
    /// </summary>
    public static FractionatorExtraState GetExtraState(in FractionatorComponent fractionator,
        PlanetFactory factory) {
        int planetId = factory.planetId;
        int fractionatorId = fractionator.id;
        int entityId = fractionator.entityId;
        if (fractionatorId <= 0) {
            return outputDic.GetOrAdd((planetId, entityId), static _ => new FractionatorExtraState());
        }
        FractionatorExtraState[] states = EnsureOutputStateArray(planetId, fractionatorId, factory);
        FractionatorExtraState state = Volatile.Read(ref states[fractionatorId]);
        if (state != null) {
            return state;
        }

        state = outputDic.GetOrAdd((planetId, entityId), static _ => new FractionatorExtraState());
        if (outputStateArraysByPlanet.TryGetValue(planetId, out FractionatorExtraStateArray stateArray)) {
            lock (stateArray.SyncRoot) {
                if ((uint)fractionatorId < (uint)stateArray.States.Length) {
                    Volatile.Write(ref stateArray.States[fractionatorId], state);
                }
            }
        }
        return state;
    }

    /// <summary>
    /// 清除指定实体对应的分馏塔扩展状态。
    /// </summary>
    public static void ClearExtraState(PlanetFactory factory, int entityId, int fractionatorId = 0) {
        if (factory == null || entityId <= 0) {
            return;
        }
        if (fractionatorId <= 0 && factory.entityPool != null
            && (uint)entityId < (uint)factory.entityPool.Length
            && factory.entityPool[entityId].id == entityId) {
            fractionatorId = factory.entityPool[entityId].fractionatorId;
        }
        int planetId = factory.planetId;
        outputDic.TryRemove((planetId, entityId), out _);
        if (fractionatorId > 0
            && outputStateArraysByPlanet.TryGetValue(planetId, out FractionatorExtraStateArray stateArray)) {
            lock (stateArray.SyncRoot) {
                FractionatorExtraState[] states = stateArray.States;
                if ((uint)fractionatorId < (uint)states.Length) {
                    Volatile.Write(ref states[fractionatorId], null);
                }
            }
        }
    }
}

/// <summary>
/// 拆除或销毁基础塔前，清掉它的多产物缓存记录。
/// </summary>
public static class FractionatorStateCleanup {
    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.RemoveEntityWithComponents))]
    private static void PlanetFactory_RemoveEntityWithComponents_Prefix(PlanetFactory __instance, int id) {
        if (__instance?.entityPool == null || (uint)id >= (uint)__instance.entityPool.Length) {
            return;
        }
        ref EntityData entity = ref __instance.entityPool[id];
        if (entity.id != id || entity.fractionatorId <= 0
            || !FractionatorTowerCatalog.IsBasicTower(entity.protoId)) {
            return;
        }
        FractionatorOutputState.ClearExtraState(__instance, id, entity.fractionatorId);
    }
}
