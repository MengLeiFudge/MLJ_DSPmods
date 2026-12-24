using DSPCore;
using FE.Compatibility.Mods;
using FE.Lifecycle;
using FE.Logic.Enhancements.Stacking;
using UnityEngine;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 高级矿物塔原型。
/// </summary>
public static class AdvancedMineralTower {
    private static ItemProto item;
    private static ModelProto model;

    /// <summary>
    /// 获取该塔的主题颜色。
    /// </summary>
    public static Color color = new(0.95f, 0.62f, 0.18f);

    /// <summary>
    /// 获取当前全局分馏堆叠上限。
    /// </summary>
    public static int MaxStack => StackingManager.GetFractionatorMaxStack();

    /// <summary>
    /// 高级塔不接入电网。
    /// </summary>
    public const float EnergyRatio = 0.0f;

    /// <summary>
    /// 获取或设置工作能耗。
    /// </summary>
    public static long workEnergyPerTick {
        get => model.prefabDesc.workEnergyPerTick;
        set => model.prefabDesc.workEnergyPerTick = value;
    }

    /// <summary>
    /// 获取或设置待机能耗。
    /// </summary>
    public static long idleEnergyPerTick {
        get => model.prefabDesc.idleEnergyPerTick;
        set => model.prefabDesc.idleEnergyPerTick = value;
    }

    /// <summary>
    /// 获取固定增产点倍率。
    /// </summary>
    public const float PlrRatio = 1.0f;

    /// <summary>
    /// 注册物品与模型原型；高级塔没有制造配方，只能由原胚培育获得。
    /// </summary>
    public static void Create() {
        item = FeatureBootstrap.RegisterItem(IFE高级矿物塔, "高级矿物塔", "I高级矿物塔",
            "Assets/fe/advanced-mineral-tower", FractionationTab.GridIndex(1, 3), 30, EItemType.Production,
            Color.white, color);
        // 高级塔由高级交互塔培育，制造来源沿用其物品名的本地化键。
        item.ProduceFrom = "培养塔";
        item.UnlockAlways().SetIconTag("gjkwt");
        model = FeatureBootstrap.AddBuildingModel("fe-advanced-mineral-tower", MFE高级矿物塔, item,
            "Entities/Prefabs/fractionator", [53, 1, 40]);
        FeatureBootstrap.BindBuildBar(item, OrbitalRing.Enable ? 6 : 5, 2, item.GridIndex % 10);
    }

    /// <summary>
    /// 应用高级矿物塔材质。
    /// </summary>
    public static void SetMaterial() => FractionatorManager.ApplyTowerMaterial(model, color);

    /// <summary>
    /// 同步生命值并关闭电网能耗。
    /// </summary>
    public static void UpdateHpAndEnergy() => FractionatorManager.ApplyTowerHpAndEnergy(model, 0f, disableHpRecover: true);
}
