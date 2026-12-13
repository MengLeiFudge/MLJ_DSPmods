using HarmonyLib;
using FE.Logic.Fractionation.Recipes;
using static FE.Logic.Fractionation.Fractionators.ProcessManager;

namespace FE.Logic.Fractionation.Fractionators.Presentation;

/// <summary>
/// 分馏塔简洁提示信息窗口的UI修改。
/// </summary>
public static class FractionatorBriefInfoPatch {
    /// <summary>
    /// 修改分馏塔简洁提示信息窗口中的速率。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(EntityBriefInfo), nameof(EntityBriefInfo.SetBriefInfo))]
    public static void EntityBriefInfo_SetBriefInfo_Postfix(ref EntityBriefInfo __instance, PlanetFactory _factory,
        int _entityId) {
        if (_factory == null || _entityId == 0)
            return;
        EntityData entityData = _factory.entityPool[_entityId];
        if (entityData.id == 0)
            return;
        if (entityData.fractionatorId > 0) {
            int fractionatorId = entityData.fractionatorId;
            FractionatorComponent fractionator = _factory.factorySystem.fractionatorPool[fractionatorId];
            if (FractionatorTowerCatalog.IsAdvancedTower(entityData.protoId)) {
                AdvancedFractionatorState state = AdvancedFractionatorRuntime.GetState(_factory, fractionatorId);
                __instance.reading0 = 0d;
                __instance.recipeId = 0;
                if (state != null) {
                    lock (state) {
                        __instance.reading0 = state.DigestingEnergy > 0d ? state.ProcessingRate * 60d : 0d;
                        __instance.recipeId = AdvancedRecipeCatalog.GetProtoId(state.SelectedRecipeId);
                    }
                }
                __instance.sign.iconId0 = (uint)__instance.recipeId;
                __instance.sign.iconType = __instance.recipeId > 0 ? 2U : 0U;
                return;
            }
            int fluidId = fractionator.fluidId;
            int productId = fractionator.productId;
            if (fluidId > 0 && productId > 0) {
                PowerConsumerComponent powerConsumer = _factory.powerSystem.consumerPool[fractionator.pcId];
                int networkId = powerConsumer.networkId;
                PowerNetwork powerNetwork = _factory.powerSystem.netPool[networkId];
                float consumerRatio = powerNetwork == null || networkId <= 0
                    ? 0.0f
                    : (float)powerNetwork.consumerRatio;
                double fluidInputCountPerCargo = 1.0;
                if (fractionator.fluidInputCount == 0)
                    fractionator.fluidInputCargoCount = 0.0f;
                else
                    fluidInputCountPerCargo = fractionator.fluidInputCargoCount > 1e-4
                        ? fractionator.fluidInputCount / (double)fractionator.fluidInputCargoCount
                        : 4.0;
                double speed = consumerRatio
                    * (FractionatorTowerCatalog.IsBasicTower(entityData.protoId)
                        ? GetBasicProcessingRate(fractionator)
                        : System.Math.Min(fractionator.fluidInputCargoCount, MaxBeltSpeed) * fluidInputCountPerCargo)
                    * 60.0;
                if (!fractionator.isWorking || consumerRatio < 0.1f)
                    speed = 0.0;
                __instance.reading0 = speed;
            }
        }
    }
}
