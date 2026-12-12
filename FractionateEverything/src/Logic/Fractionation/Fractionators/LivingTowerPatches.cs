using HarmonyLib;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 高级生命塔的耐久与拆除边界：无人机不维修，拆除返还缓存，损毁不返还。
/// </summary>
public static class LivingTowerPatches {
    /// <summary>
    /// 从无人机候选评分中排除高级塔。
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(ConstructionSystem), nameof(ConstructionSystem.GetRepairValue))]
    private static bool ConstructionSystem_GetRepairValue_Prefix(ConstructionSystem __instance,
        ref ConstructStat constructStat, ref float __result) {
        if (!IsAdvancedTowerEntity(__instance.factory, constructStat.entityId)) {
            return true;
        }
        __result = float.MinValue;
        return false;
    }

    /// <summary>评分被本域排除的塔不进入机甲和基站的候选表，避免原版把零维修者的负需求提升到1。</summary>
    /// <param name="value2">由GetRepairValue给出的候选评分。</param>
    /// <returns>正常建筑继续插入候选表。</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(ConstructionModuleComponent), nameof(ConstructionModuleComponent.InsertRepairTarget))]
    private static bool ConstructionModule_InsertRepairTarget_Prefix(float value2) => value2 != float.MinValue;

    /// <summary>出动前清除旧存档保留的生命塔候选及分配，机甲与战场分析基站共用此入口。</summary>
    /// <param name="__instance">本次准备出动的建造模块。</param>
    /// <param name="factory">模块所在星球。</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(ConstructionModuleComponent), nameof(ConstructionModuleComponent.PreLaunchDrone))]
    private static void ConstructionModule_PreLaunchDrone_Prefix(ConstructionModuleComponent __instance,
        PlanetFactory factory) {
        var targets = __instance.repairTargets;
        if (targets == null || targets.Length == 0 || targets[0].objectId == 0) { return; }
        int end = 0;
        while (end < targets.Length && targets[end].objectId != 0) { end++; }
        for (int i = end - 1; i >= 0; i--) {
            int id = targets[i].objectId;
            if (id <= 0 || id >= factory.constructionSystem.constructStats.buffer.Length) { continue; }
            ref ConstructStat stat = ref factory.constructionSystem.constructStats.buffer[id];
            if (!IsAdvancedTowerEntity(factory, stat.entityId)) { continue; }
            stat.repairerModuleId = 0;
            stat.repairerValue = 0f;
            __instance.RemoveRepairTarget(id);
        }
    }

    /// <summary>
    /// 禁止高级塔申请维修无人机。
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(ConstructionSystem), nameof(ConstructionSystem.GetRepairDroneDemand))]
    private static bool ConstructionSystem_GetRepairDroneDemand_Prefix(ConstructionSystem __instance,
        ref ConstructStat constructStat, ref float __result) {
        if (!IsAdvancedTowerEntity(__instance.factory, constructStat.entityId)) {
            return true;
        }
        __result = -1000f;
        return false;
    }

    /// <summary>
    /// 阻止已经分配的无人机继续给高级塔回复耐久。
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(ConstructionSystem), nameof(ConstructionSystem.Repair))]
    private static bool ConstructionSystem_Repair_Prefix(ConstructionSystem __instance,
        int entityId, ref bool __result) {
        if (!IsAdvancedTowerEntity(__instance.factory, entityId)) {
            return true;
        }
        int id = __instance.factory.entityPool[entityId].constructStatId;
        if (id > 0 && id < __instance.constructStats.buffer.Length) {
            ref ConstructStat stat = ref __instance.constructStats.buffer[id];
            if (stat.repairerCount > 0) { stat.repairerCount--; }
        }
        __result = true;
        return false;
    }

    /// <summary>
    /// 高级塔拆除时接管原版单输入返还；基础塔拆除前先返还扩展产物列表中的副产物与残留旧产物，再交由原版返还首产物和流体缓存。
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(FactorySystem), nameof(FactorySystem.TakeBackItems_Fractionator))]
    private static bool FactorySystem_TakeBackItems_Fractionator_Prefix(FactorySystem __instance,
        Player player, int fracId) {
        if (__instance?.factory == null || fracId <= 0 || fracId >= __instance.fractionatorPool.Length) {
            return true;
        }
        ref FractionatorComponent fractionator = ref __instance.fractionatorPool[fracId];
        if (fractionator.id != fracId) {
            return true;
        }
        if (IsAdvancedTowerEntity(__instance.factory, fractionator.entityId)) {
            AdvancedFractionatorRuntime.ReturnAndRemoveState(__instance.factory, fracId,
                returnContents: true, player: player);
            return false;
        }
        if (IsBasicTowerEntity(__instance.factory, fractionator.entityId)) {
            ReturnBasicTowerExtraProducts(ref fractionator, __instance.factory, player);
        }
        return true;
    }

    private static void ReturnBasicTowerExtraProducts(ref FractionatorComponent fractionator,
        PlanetFactory factory, Player player) {
        if (!FractionatorOutputState.TryGetExtraState(factory, fractionator.entityId, out var extraState)) {
            return;
        }
        Player targetPlayer = player ?? GameMain.mainPlayer;
        System.Collections.Generic.List<(int ItemId, int Count)> extraReturns = null;
        lock (extraState) {
            bool matchedPrimary = false;
            foreach (var product in extraState.Products) {
                if (product.itemId <= 0 || product.count <= 0) {
                    continue;
                }
                if (!matchedPrimary && product.itemId == fractionator.productId) {
                    matchedPrimary = true;
                    fractionator.productOutputCount = product.count;
                    continue;
                }
                extraReturns ??= [];
                extraReturns.Add((product.itemId, product.count));
            }
            extraState.Products.Clear();
            extraState.InvalidateFullProductCache();
            extraState.ClearRuntimeSchema();
        }
        FractionatorOutputState.ClearExtraState(factory, fractionator.entityId);
        if (targetPlayer == null || extraReturns == null) {
            return;
        }
        foreach (var (itemId, count) in extraReturns) {
            int returned = targetPlayer.TryAddItemToPackage(itemId, count, 0, throwTrash: true);
            if (returned > 0 && ReferenceEquals(targetPlayer, GameMain.mainPlayer)) {
                UIItemup.Up(itemId, returned);
            }
        }
    }

    /// <summary>
    /// 在原版组件被移除前结算高级塔缓存。
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.RemoveEntityWithComponents))]
    private static void PlanetFactory_RemoveEntityWithComponents_Prefix(PlanetFactory __instance,
        int id) {
        if (id <= 0 || id >= __instance.entityPool.Length) {
            return;
        }
        ref EntityData entity = ref __instance.entityPool[id];
        if (entity.id != id || entity.fractionatorId <= 0
            || !FractionatorTowerCatalog.IsAdvancedTower(entity.protoId)) {
            return;
        }
        AdvancedFractionatorRuntime.ReturnAndRemoveState(__instance, entity.fractionatorId,
            returnContents: false);
    }

    private static bool IsAdvancedTowerEntity(PlanetFactory factory, int entityId) {
        if (factory == null || entityId <= 0 || entityId >= factory.entityPool.Length) {
            return false;
        }
        ref EntityData entity = ref factory.entityPool[entityId];
        return entity.id == entityId && FractionatorTowerCatalog.IsAdvancedTower(entity.protoId);
    }

    private static bool IsBasicTowerEntity(PlanetFactory factory, int entityId) {
        if (factory == null || entityId <= 0 || entityId >= factory.entityPool.Length) {
            return false;
        }
        ref EntityData entity = ref factory.entityPool[entityId];
        return entity.id == entityId && FractionatorTowerCatalog.IsBasicTower(entity.protoId);
    }
}
