using System;
using System.IO;
using FE.Logic.Enhancements.Stacking;
using HarmonyLib;
using UnityEngine;
using static FE.Logic.Fractionation.Fractionators.ProcessManager;
using static FE.Utils.Utils;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 分馏塔原型注册、缓存扩展、固定运行属性和分馏塔实例状态存档入口。
/// </summary>
public static class FractionatorManager {
    public static void AddFractionators() {
        //assembler-mk-1至assembler-mk-4，但对于分馏塔而言太暗，需要适当增加亮度
        //new(1.0f, 0.6596f, 0.3066f)
        //new(0.0f, 1.0f, 0.9112f)
        //new(0.3726f, 0.8f, 1.0f)
        //new(0.549f, 0.5922f, 0.6235f)

        BasicMineralTower.Create();
        BasicAnalysisTower.Create();
        AdvancedMineralTower.Create();
        AdvancedInteractionTower.Create();
        AdvancedConversionTower.Create();
    }

    internal static void ApplyTowerMaterial(ModelProto model, Color color) {
        Material main = new(model.prefabDesc.lodMaterials[0][0]) { color = color };
        Material black = model.prefabDesc.lodMaterials[0][1];
        Material glass = model.prefabDesc.lodMaterials[0][2];
        Material glassDetail = model.prefabDesc.lodMaterials[0][3];
        Material lod = new(model.prefabDesc.lodMaterials[1][0]) { color = color };
        Material lod2 = new(model.prefabDesc.lodMaterials[2][0]) { color = color };
        model.prefabDesc.materials = [main, black];
        model.prefabDesc.lodMaterials = [
            [main, black, glass, glassDetail],
            [lod, black, glass, glassDetail],
            [lod2, black, glass, glassDetail],
            null,
        ];
    }

    internal static void ApplyTowerHpAndEnergy(ModelProto model, float energyRatio, bool disableHpRecover) {
        ModelProto fractionatorModel = LDB.models.Select(M分馏塔);
        model.HpMax = fractionatorModel.HpMax;
        if (disableHpRecover) {
            model.HpRecover = 0;
        }
        model.prefabDesc.workEnergyPerTick = (long)(fractionatorModel.prefabDesc.workEnergyPerTick * energyRatio);
        model.prefabDesc.idleEnergyPerTick = (long)(fractionatorModel.prefabDesc.idleEnergyPerTick * energyRatio);
    }

    public static void SetFractionatorMaterial() {
        BasicMineralTower.SetMaterial();
        BasicAnalysisTower.SetMaterial();
        AdvancedMineralTower.SetMaterial();
        AdvancedInteractionTower.SetMaterial();
        AdvancedConversionTower.SetMaterial();
    }

    public static void UpdateHpAndEnergy() {
        BasicMineralTower.UpdateHpAndEnergy();
        BasicAnalysisTower.UpdateHpAndEnergy();
        AdvancedMineralTower.UpdateHpAndEnergy();
        AdvancedInteractionTower.UpdateHpAndEnergy();
        AdvancedConversionTower.UpdateHpAndEnergy();
    }

    /// <summary>
    /// 原版分馏塔的输入缓存上限，单位是堆（原版按输入货物数计，不按件数）。
    /// </summary>
    /// <remarks>原版处理速度取 min(输入堆数, 30) × 平均堆叠，至少缓存 30 堆才能跑满传送带，40 堆留出余量。</remarks>
    public const int VanillaFluidInputCargoMax = 40;

    /// <summary>
    /// 按当前全局堆叠刷新分馏塔原型和已放置分馏塔的缓存上限。
    /// </summary>
    /// <remarks>
    /// <para>高级塔输入为40堆件数，基础塔输入为20堆件数；原版输入按40个货物计，FE两项输出阈值为5乘当前集装层数件，原版塔在六层接管前保持20件。</para>
    /// <para>FE 塔运行时直接读当前上限，这些原版字段供原版逻辑、窗口和生产统计读取。</para>
    /// </remarks>
    public static void SetFractionatorCacheSize() {
        foreach (ModelProto modelProto in LDB.models.dataArray) {
            if (modelProto.prefabDesc.isFractionator) {
                modelProto.prefabDesc.fracFluidInputMax =
                    GetFluidInputMax(FractionatorTowerCatalog.IsActiveFractionatorModel(modelProto.ID),
                        modelProto.ID is MFE高级矿物塔 or MFE高级交互塔 or MFE高级转化塔);
                int outputCapacity = GetOutputCapacity(FractionatorTowerCatalog.IsActiveFractionatorModel(modelProto.ID));
                modelProto.prefabDesc.fracProductOutputMax = outputCapacity;
                modelProto.prefabDesc.fracFluidOutputMax = outputCapacity;
            }
        }

        // 原型只影响新建的塔；已放置的塔在建造或读档时复制过旧值，需要逐个同步。
        GameData data = GameMain.data;
        if (data?.factories == null) {
            return;
        }
        for (int i = 0; i < data.factoryCount; i++) {
            SyncPlacedFractionatorCaches(data.factories[i]?.factorySystem);
        }
    }

    /// <summary>
    /// 读档后按塔型写入已放置分馏塔的缓存上限。
    /// </summary>
    /// <remarks>实体池先于分馏组件读入，此时已能按建筑 ID 区分 FE 塔与原版塔。</remarks>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(FactorySystem), nameof(FactorySystem.Import))]
    public static void FactorySystem_Import_Postfix(FactorySystem __instance) {
        SyncPlacedFractionatorCaches(__instance);
    }

    /// <summary>
    /// 同步一个星球上所有已放置分馏塔的缓存上限。
    /// </summary>
    /// <param name="factorySystem">星球的工厂系统；为空时不处理。</param>
    private static void SyncPlacedFractionatorCaches(FactorySystem factorySystem) {
        FractionatorComponent[] pool = factorySystem?.fractionatorPool;
        EntityData[] entityPool = factorySystem?.factory?.entityPool;
        if (pool == null || entityPool == null) {
            return;
        }
        int cursor = Math.Min(factorySystem.fractionatorCursor, pool.Length);
        for (int i = 1; i < cursor; i++) {
            ref FractionatorComponent fractionator = ref pool[i];
            if (fractionator.id != i) {
                continue;
            }
            int entityId = fractionator.entityId;
            bool activeFractionator = entityId > 0 && entityId < entityPool.Length
                && FractionatorTowerCatalog.IsActiveFractionator(entityPool[entityId].protoId);
            fractionator.fluidInputMax = GetFluidInputMax(activeFractionator,
                activeFractionator && FractionatorTowerCatalog.IsAdvancedTower(entityPool[entityId].protoId));
            fractionator.productOutputMax = GetOutputCapacity(activeFractionator);
            fractionator.fluidOutputMax = GetOutputCapacity(activeFractionator);
        }
    }

    /// <summary>
    /// 返回原版字段 fluidInputMax 应写入的值。
    /// </summary>
    /// <param name="activeFractionator">是否为五座 FE 塔之一。</param>
    /// <param name="advanced">是否为高级塔。</param>
    /// <returns>高级/基础塔为40/20堆件数，原版塔为40个货物。</returns>
    private static int GetFluidInputMax(bool activeFractionator, bool advanced) =>
        advanced ? AdvancedFractionatorRuntime.InputCapacity : activeFractionator ? BufferCapacity : VanillaFluidInputCargoMax;

    /// <summary>
    /// 返回FE流动输入共享件数上限：高级塔40堆，基础塔20堆。
    /// </summary>
    public static int FluidInputCargoMax(this ItemProto fractionator) =>
        FractionatorTowerCatalog.IsAdvancedTower(fractionator.ID) ? AdvancedFractionatorRuntime.InputCapacity : BufferCapacity;

    /// <summary>
    /// 返回产物输出件数阈值：5乘当前集装层数，完整本批可以越界。
    /// </summary>
    public static int ProductOutputMax(this ItemProto fractionator) =>
        GetOutputCapacity(FractionatorTowerCatalog.IsActiveFractionator(fractionator.ID));

    /// <summary>
    /// 返回流动输出件数阈值：5乘当前集装层数，完整本批可以越界。
    /// </summary>
    public static int FluidOutputMax(this ItemProto fractionator) =>
        GetOutputCapacity(FractionatorTowerCatalog.IsActiveFractionator(fractionator.ID));

    /// <summary>原版塔在FE接管前保持20件输出阈值，FE塔按自身成长层数计算。</summary>
    /// <param name="activeFractionator">是否为FE五塔之一。</param>
    /// <returns>本批开始前比较的件数阈值。</returns>
    private static int GetOutputCapacity(bool activeFractionator) => activeFractionator
        ? OutputCapacity : 5 * StackingManager.GetCompatibleMaxStack(4);

    /// <summary>
    /// 读取分馏塔当前允许的处理堆叠上限；该值来自全局堆叠科技，不属于建筑等级。
    /// </summary>
    public static int MaxStack(this ItemProto building) =>
        building != null && FractionatorTowerCatalog.IsActiveFractionator(building.ID)
            ? StackingManager.GetFractionatorMaxStack()
            : 1;

    /// <summary>
    /// 读取分馏塔的固定增产点倍率。
    /// </summary>
    public static float PlrRatio(this ItemProto building) => 1.0f;

    #region 模组存档接口实现

    public static void Import(BinaryReader r) {
        r.ReadBlocks(
            ("OutputExtend", FractionatorOutputState.OutputExtendImportLegacy),
            ("OutputState", FractionatorOutputState.OutputExtendImport),
            ("AdvancedRuntime", AdvancedFractionatorRuntime.ImportLegacy),
            ("AdvancedState", AdvancedFractionatorRuntime.Import)
        );
    }

    public static void Export(BinaryWriter w) {
        w.WriteBlocks(
            ("OutputState", FractionatorOutputState.OutputExtendExport),
            ("AdvancedState", AdvancedFractionatorRuntime.Export)
        );
    }

    public static void IntoOtherSave() {
        FractionatorOutputState.OutputExtendIntoOtherSave();
        AdvancedFractionatorRuntime.IntoOtherSave();
    }

    #endregion
}
