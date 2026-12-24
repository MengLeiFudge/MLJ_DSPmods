using DSPCore;
using FE.Compatibility.Mods;
using FE.Lifecycle;
using FE.Logic.Enhancements.Stacking;
using UnityEngine;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 高级转化塔（沿用 2.x 转化塔的物理原型 ID）。
/// </summary>
public static class AdvancedConversionTower {
    private static ItemProto item;
    private static ModelProto model;
    /// <summary>
    /// 保存该分馏塔原型使用的主题颜色。
    /// </summary>
    public static Color color = new(0.58f, 0.38f, 0.95f);

    /// <summary>
    /// 读取该建筑当前允许的分馏处理堆叠上限。
    /// </summary>
    public static int MaxStack => StackingManager.GetFractionatorMaxStack();
    /// <summary>
    /// 相对原版分馏塔的能耗倍率。高级塔以矩阵为食物、不耗电，固定为 0。
    /// </summary>
    public const float EnergyRatio = 0.0f;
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
        item = FeatureBootstrap.RegisterItem(IFE高级转化塔, "转化塔", "I转化塔",
            "Assets/fe/conversion-tower", FractionationTab.GridIndex(1, 4), 30, EItemType.Production,
            Color.white, color);
        // 高级塔由高级交互塔培育，制造来源沿用其物品名的本地化键。
        item.ProduceFrom = "培养塔";
        item.UnlockAlways().SetIconTag("zht");
        model = FeatureBootstrap.AddBuildingModel("fe-advanced-conversion-tower", MFE高级转化塔, item,
            "Entities/Prefabs/fractionator", [53, 1, 40]);
        FeatureBootstrap.BindBuildBar(item, OrbitalRing.Enable ? 6 : 5, 2, item.GridIndex % 10);
    }

    /// <summary>
    /// 应用该分馏塔的模型材质和颜色配置。
    /// </summary>
    public static void SetMaterial() => FractionatorManager.ApplyTowerMaterial(model, color);

    /// <summary>
    /// 按当前固定原型参数刷新该分馏塔的生命值和能耗。
    /// </summary>
    public static void UpdateHpAndEnergy() => FractionatorManager.ApplyTowerHpAndEnergy(model, EnergyRatio, disableHpRecover: true);

}
