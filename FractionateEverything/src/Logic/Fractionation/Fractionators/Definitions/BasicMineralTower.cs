using DSPCore;
using FE.Compatibility.Mods;
using FE.Lifecycle;
using FE.Logic.Enhancements.Stacking;
using UnityEngine;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 基础矿物塔（沿用 2.x 复制塔的物理原型 ID）。
/// </summary>
public static class BasicMineralTower {
    private static ItemProto item;
    private static RecipeProto recipe;
    private static ModelProto model;
    /// <summary>
    /// 保存该分馏塔原型使用的主题颜色。
    /// </summary>
    public static Color color = new(0.22f, 0.9f, 0.38f);

    /// <summary>
    /// 读取该建筑当前允许的分馏处理堆叠上限。
    /// </summary>
    public static int MaxStack => StackingManager.GetFractionatorMaxStack();
    /// <summary>
    /// 相对原版分馏塔的能耗倍率。基础塔与原版一致，固定为 1。
    /// </summary>
    public const float EnergyRatio = 1.0f;
    /// <summary>
    /// 读取该建筑当前每 tick 工作能耗。
    /// </summary>
    public static long workEnergyPerTick {
        get => model.prefabDesc.workEnergyPerTick;
        set => model.prefabDesc.workEnergyPerTick = value;
    }
    /// <summary>
    /// 读取该建筑当前每 tick 待机能耗。
    /// </summary>
    public static long idleEnergyPerTick {
        get => model.prefabDesc.idleEnergyPerTick;
        set => model.prefabDesc.idleEnergyPerTick = value;
    }
    /// <summary>
    /// 读取当前固定增产点倍率；不再由旧建筑等级改变。
    /// </summary>
    public const float PlrRatio = 1.0f;
    /// <summary>
    /// 创建并注册该分馏塔的物品、配方和模型原型。
    /// </summary>
    public static void Create() {
        item = FeatureBootstrap.RegisterItem(IFE基础矿物塔, "复制塔", "I复制塔",
            "Assets/fe/mineral-copy-tower", FractionationTab.GridIndex(1, 2), 30, EItemType.Production,
            Color.white, color);
        recipe = FeatureBootstrap.RegisterRecipe(FeatureBootstrap.Content, RFE基础矿物塔,
            ERecipeType.Assemble, 240, [I石材, I铁块, OrbitalRing.Enable ? IOR电路控制元件 : I电路板],
            [10, 20, 5], [IFE基础矿物塔], [1],
            "I复制塔", item.GridIndex, item.Name).SetProductive(false);
        item.UnlockAlways().SetIconTag("fzt");
        model = FeatureBootstrap.AddBuildingModel("fe-basic-mineral-tower", MFE基础矿物塔, item,
            "Entities/Prefabs/fractionator", [53, 11, 12, 1, 40]);
        FeatureBootstrap.BindBuildBar(item, OrbitalRing.Enable ? 6 : 5, 2, item.GridIndex % 10);
    }

    /// <summary>
    /// 应用该分馏塔的模型材质和颜色配置。
    /// </summary>
    public static void SetMaterial() => FractionatorManager.ApplyTowerMaterial(model, color);

    /// <summary>
    /// 按当前固定原型参数刷新该分馏塔的生命值和能耗。
    /// </summary>
    public static void UpdateHpAndEnergy() => FractionatorManager.ApplyTowerHpAndEnergy(model, EnergyRatio, disableHpRecover: false);

}
