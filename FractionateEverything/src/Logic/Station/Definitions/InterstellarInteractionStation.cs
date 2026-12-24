using DSPCore;
using FE.Compatibility.Mods;
using FE.Lifecycle;
using FE.Logic.Civilization;
using FE.Logic.Enhancements.Stacking;
using UnityEngine;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Station.Definitions;

/// <summary>
/// 星际物流交互站
/// </summary>
public static class InterstellarInteractionStation {
    private static ItemProto item;
    private static RecipeProto recipe;
    private static ModelProto model;
    public static Color color = new(0.8f, 0.3f, 0.6f);

    public static int MaxStack => StackingManager.GetLogisticStationMaxStack();
    public const float InteractEnergyRatio = 1.0f;
    public static long workEnergyPerTick {
        get => model.prefabDesc.workEnergyPerTick;
        set => model.prefabDesc.workEnergyPerTick = value;
    }
    public static long idleEnergyPerTick {
        get => model.prefabDesc.idleEnergyPerTick;
        set => model.prefabDesc.idleEnergyPerTick = value;
    }

    public static void Create() {
        item = FeatureBootstrap.RegisterItem(IFE星际物流交互站, "星际物流交互站", "I星际物流交互站",
            "Assets/fe/interstellar-interaction-station", FractionationTab.GridIndex(3, 7), 10, EItemType.Production,
            Color.white, color).SetIconTag("xjjhz");
        recipe = FeatureBootstrap.RegisterRecipe(FeatureBootstrap.Content, RFE星际物流交互站,
            ERecipeType.Assemble, 1800, [I星际物流运输站, IFE基础矿物塔, IFE基础解析塔], [1, 4, 4],
            [IFE星际物流交互站], [1],
            "I星际物流交互站", item.GridIndex, item.Name).SetProductive(false).SetIconTag(item.IconTag);
        model = FeatureBootstrap.AddBuildingModel("fe-interstellar-interaction-station", MFE星际物流交互站, item,
            "Entities/Prefabs/interstellar-logistic-station", [53, 24, 38, 12, 10, 1, 40]);
        FeatureBootstrap.BindBuildBar(item, OrbitalRing.Enable ? 6 : 5, 2, item.GridIndex % 10);
        //设定升降级关系
        ItemProto oriItem = LDB.items.Select(I星际物流运输站);
        int[] upgrades = [I星际物流运输站, IFE星际物流交互站];
        oriItem.Upgrades = upgrades;
        oriItem.Grade = 1;
        item.Upgrades = upgrades;
        item.Grade = 2;
    }

    public static void SetMaterial() => StationManager.ApplyStationMaterial(model, color);

    public static void UpdateHpAndEnergy() {
        ModelProto stationModel = LDB.models.Select(M星际物流运输站);
        model.HpMax = stationModel.HpMax;
        model.prefabDesc.stationMaxItemKinds = stationModel.prefabDesc.stationMaxItemKinds;
        model.prefabDesc.stationMaxItemCount = stationModel.prefabDesc.stationMaxItemCount;
        double powerRatio = GrowthTechnologyManager.InteractionStationPowerRatio;
        model.prefabDesc.stationMaxEnergyAcc = (long)(stationModel.prefabDesc.stationMaxEnergyAcc * powerRatio);
        workEnergyPerTick = (long)(stationModel.prefabDesc.workEnergyPerTick * powerRatio);
        idleEnergyPerTick = stationModel.prefabDesc.idleEnergyPerTick;
    }
}
