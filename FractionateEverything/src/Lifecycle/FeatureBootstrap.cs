using DSPCore;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Monument;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Items;
using FE.Logic.Station;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Lifecycle;

/// <summary>
/// FE 功能域的启动编排入口，避免插件主类直接硬编码所有 manager 生命周期。
/// </summary>
public static class FeatureBootstrap {
    private static bool finished;

    internal static ModContext Mod { get; set; }

    internal static ProtoPhaseContext Content { get; private set; }

    internal static void NotifyProductionChanged() => Mod?.NotifyProductionChanged();

    internal static ItemProto RegisterItem(int id, string name, string description, string iconPath,
        int gridIndex, int stackSize, EItemType type, Color iconColor, Color iconBgColor) {
        ItemProto item = new() {
            ID = id,
            Name = name,
            Description = description,
            IconPath = iconPath,
            GridIndex = gridIndex,
            StackSize = stackSize,
            Type = type,
            DescFields = [],
            Upgrades = [],
            MiningFrom = "",
            ProduceFrom = "",
        };
        item.SetCargoColors(iconColor, iconBgColor);
        return Content.RegisterItem(item);
    }

    internal static RecipeProto RegisterRecipe(ProtoPhaseContext data, int id, ERecipeType type, int timeSpend,
        int[] items, int[] itemCounts, int[] results, int[] resultCounts,
        string description, int gridIndex, string name, string iconPath = "") {
        RecipeProto recipe = new() {
            ID = id,
            Type = type,
            TimeSpend = timeSpend,
            Items = items,
            ItemCounts = itemCounts,
            Results = results,
            ResultCounts = resultCounts,
            Description = description,
            GridIndex = gridIndex,
            Name = name,
            IconPath = iconPath,
            Handcraft = true,
            Explicit = true,
        };
        return data.RegisterRecipe(recipe);
    }

    internal static ModelProto AddBuildingModel(string stableKey, int preferredModelId, ItemProto item,
        string prefabPath, int[] descFields) {
        item.DescFields = descFields;
        return Content.AddBuildingModel(new ProtoStableId(stableKey, preferredModelId), item, prefabPath);
    }

    internal static void BindBuildBar(ItemProto item, int category, int row, int index) {
        Mod.BindBuildBar(new BuildBarSlot(category, row, index), item.ID);
    }

    internal static TechProto RegisterTech(int id, string name, string description, string conclusion,
        string iconPath, int[] preTechs, int[] items, int[] itemPoints, long hashNeeded,
        int[] unlockRecipes, Vector2 position) {
        TechProto tech = new() {
            ID = id,
            Name = name,
            Desc = description,
            Conclusion = conclusion,
            IconPath = iconPath,
            PreTechs = preTechs,
            PreTechsImplicit = [],
            PreItem = [],
            Items = items,
            ItemPoints = itemPoints,
            HashNeeded = hashNeeded,
            UnlockRecipes = unlockRecipes,
            UnlockFunctions = [],
            UnlockValues = [],
            AddItems = [],
            AddItemCounts = [],
            PropertyOverrideItems = [],
            PropertyItemCounts = [],
            Position = position,
            Published = true,
            IsLabTech = items.Length > 0,
        };
        return Content.RegisterTech(tech);
    }

    public static void PreAddData(ProtoPhaseContext data) {
        Content = data;
        try {
            string tabIcon = data.TryGetTech(T重氢分馏, out TechProto fracTech) ? fracTech.IconPath ?? "" : "";
            FractionateEverything.FractionationTab = Mod.RegisterTab("FE.Tab", "分馏页面", tabIcon);
            FractionateEverything.tab分馏 = FractionateEverything.FractionationTab.Value;
            RegisterContent();
        } finally {
            Content = null;
        }
    }

    private static void RegisterContent() {
        // 添加生命工业使用的核心物品与原胚
        ItemManager.AddCoreItemsAndPrototypes();
        MonumentCatalog.PreAdd();
        // 初步添加分馏塔
        FractionatorManager.AddFractionators();
        // 初步添加物流交互站
        StationManager.AddStations();
        // 添加第一页物流交互科技与第二页成长科技。
        GrowthTechnologyManager.AddTechs();
        // 添加指引手册
        TutorialManager.AddTutorials();
        RecipeManager.RegisterAdvancedRecipeProtos();
    }

    private static void PostAddData() {
        MonumentCatalog.FinalizeSails();
        // 设置分馏塔、物流交互站颜色
        FractionatorManager.SetFractionatorMaterial();
        StationManager.SetStationMaterial();
    }

    /// <summary>
    /// 在所有内容添加完毕后，再执行的代码。
    /// </summary>
    public static void FinalAction() {
        if (finished) {
            return;
        }

        PostAddData();
        GrowthTechnologyManager.FinalizeResearchCosts();
        StackingManager.ApplyVanillaTechProtoOverrides();
        GrowthTechnologyManager.ApplyTechLayout();
        AdvancedRecipeCatalog.DetachFromItemRecipes();
        PreloadAndInitAll();
        // 获取部分数据，例如传送带最大速度等
        ProcessManager.Init();
        // 每次启动只在最终原型加载后计算一次统一价值，包含丰碑弹药的投入估值。
        ItemManager.CalculateItemValues();
        MatrixNutrition.Initialize();
        // 将物品分类到各个矩阵层级中
        ItemManager.ClassifyItemsToMatrix();
        // 此时尚无玩家；必须先设置原型生命值与能耗，再由存档创建 SkillSystem 的生命值缓存。
        FractionatorManager.UpdateHpAndEnergy();
        StationManager.UpdateHpAndEnergy();
        // SetFractionatorCacheSize 用到了 Init 生成的数据
        FractionatorManager.SetFractionatorCacheSize();
        // AddFracRecipes 用到了 Init 生成的数据
        MetadataExtraction.RegisterSources();
        RecipeManager.AddFracRecipes();
        FractionationTabLayout.Apply();
        MonumentManager.InitializeCatalog();
        MonumentLoading.Initialize();
        CivilizationModule.Initialize();
        VanillaRecipeManager.AddVanillaRecipes();
        // CalculateItemModSaveCount 用到了 CalculateItemValues 生成的数据
        StationManager.CalculateItemModSaveCount();
        finished = true;
    }

    private static void PreloadAndInitAll() {
        ItemProto.InitFuelNeeds();
        ItemProto.InitTurretNeeds();
        ItemProto.InitFluids();
        ItemProto.InitTurrets();
        ItemProto.InitEnemyDropTables();
        ItemProto.InitConstructableItems();
        ItemProto.InitItemIds();
        ItemProto.InitItemIndices();
        ItemProto.InitMechaMaterials();
        ItemProto.InitFighterIndices();
        ItemProto.InitPowerFacilityIndices();
        ItemProto.InitProductionMask();
        ModelProto.InitMaxModelIndex();
        ModelProto.InitModelIndices();
        ModelProto.InitModelOrders();
        RecipeProto.InitRecipeItems();
        RecipeProto.InitFractionatorNeeds();
        SignalProtoSet.InitSignalKeyIdPairs();
        RaycastLogic.LoadStatic();
        // 重新设定堆叠大小
        StorageComponent.staticLoaded = false;
        StorageComponent.LoadStatic();
    }
}
