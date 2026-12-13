using System;

using HarmonyLib;
using NebulaAPI;

using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Fractionation.Recipes;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 分馏塔配方与满堆输出设置的复制粘贴、蓝图参数和联机命令入口。
/// </summary>
public static class AdvancedRecipeSelectionSync {
    private const int ParameterMagic = 0x46524543;
    private const int ParameterVersion = 1;
    private const int StackOutputMagic = 0x46525354;
    private const int StackOutputVersion = 1;

    /// <summary>
    /// 设置选定配方，并在本地手动操作时发送 Nebula 建筑变更包。
    /// </summary>
    public static bool SetSelectedRecipeAndSync(PlanetFactory factory, int entityId, int recipeId,
        bool manual = false) {
        if (!TryGetFractionatorId(factory, entityId, out int fractionatorId)
            || !FractionatorTowerCatalog.IsAdvancedTower(factory.entityPool[entityId].protoId)) {
            return false;
        }
        if (!AdvancedFractionatorRuntime.SetSelectedRecipe(factory, fractionatorId, recipeId)) {
            return false;
        }
#if !FE_STANDALONE
        if (manual && NebulaModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsOthers()) {
            int buildingId = factory.entityPool[entityId].protoId;
            NebulaModAPI.MultiplayerSession.Network.SendPacket(
                new BuildingChangePacket(buildingId, 2, factory.planetId, entityId, recipeId));
        }
#endif
        return true;
    }

    /// <summary>
    /// 应用收到的配方选择；只有通过当前建筑与研究校验时返回 <see langword="true"/>。
    /// </summary>
    public static bool ApplyPacket(int planetId, int entityId, int recipeId) {
        PlanetFactory factory = GetFactory(planetId);
        return factory != null && SetSelectedRecipeAndSync(factory, entityId, recipeId);
    }

    /// <summary>读取指定塔的满堆输出设置，未初始化时默认开启。</summary>
    public static bool GetRequireFullStack(PlanetFactory factory, int entityId) {
        if (!TryGetFractionatorId(factory, entityId, out int fractionatorId)) { return true; }
        if (FractionatorTowerCatalog.IsAdvancedTower(factory.entityPool[entityId].protoId)) {
            AdvancedFractionatorState state = AdvancedFractionatorRuntime.GetState(factory, fractionatorId);
            if (state == null) { return true; }
            lock (state) { return state.RequireFullStackOutput; }
        }
        if (!FractionatorOutputState.TryGetExtraState(factory, entityId, out var extraState)) { return true; }
        lock (extraState) { return extraState.RequireFullStackOutput; }
    }

    /// <summary>更新指定塔的满堆输出设置，本地手动操作时向联机玩家同步。</summary>
    public static bool SetRequireFullStackAndSync(PlanetFactory factory, int entityId, bool requireFullStack,
        bool manual = false) {
        if (!TryGetFractionatorId(factory, entityId, out int fractionatorId)) { return false; }
        int buildingId = factory.entityPool[entityId].protoId;
        if (FractionatorTowerCatalog.IsAdvancedTower(buildingId)) {
            AdvancedFractionatorState state = AdvancedFractionatorRuntime.GetOrCreateState(factory, fractionatorId);
            lock (state) {
                state.SnapshotDirty |= state.RequireFullStackOutput != requireFullStack;
                state.RequireFullStackOutput = requireFullStack;
            }
        } else {
            ref FractionatorComponent fractionator = ref factory.factorySystem.fractionatorPool[fractionatorId];
            var state = FractionatorOutputState.GetExtraState(in fractionator, factory);
            lock (state) { state.RequireFullStackOutput = requireFullStack; }
        }
#if !FE_STANDALONE
        if (manual && NebulaModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsOthers()) {
            NebulaModAPI.MultiplayerSession.Network.SendPacket(
                new BuildingChangePacket(buildingId, 3, factory.planetId, entityId, requireFullStack ? 1 : 0));
        }
#endif
        return true;
    }

    /// <summary>按收到的行星与实体身份应用满堆输出设置。</summary>
    public static bool ApplyRequireFullStackPacket(int planetId, int entityId, bool requireFullStack) =>
        SetRequireFullStackAndSync(GetFactory(planetId), entityId, requireFullStack, manual: false);

    /// <summary>分馏塔设置随原版剪贴板保存。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.CopyFromFactoryObject))]
    private static void BuildingParameters_CopyFromFactoryObject_Postfix(ref BuildingParameters __instance,
        int objectId, PlanetFactory factory, bool __result) {
        if (!__result || !TryGetFractionatorId(factory, objectId, out int fractionatorId)) { return; }
        __instance.parameters = WriteTowerParameters(factory, objectId, fractionatorId, __instance.parameters);
    }

    /// <summary>分馏塔只接受同型设置，高级塔额外校验配方资格。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.CanPasteToFactoryObject))]
    private static void BuildingParameters_CanPasteToFactoryObject_Postfix(BuildingParameters __instance,
        int objectId, PlanetFactory factory, ref bool __result) {
        if (FractionatorTowerCatalog.IsActiveFractionator(__instance.itemId)) {
            __result = CanPasteSettings(__instance, factory, objectId, out _);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.PasteToFactoryObject))]
    private static bool BuildingParameters_PasteToFactoryObject_Prefix(BuildingParameters __instance,
        int objectId, PlanetFactory factory, ref bool __result) {
        if (!FractionatorTowerCatalog.IsActiveFractionator(__instance.itemId)) { return true; }
        __result = CanPasteSettings(__instance, factory, objectId, out int recipeId)
            && (!FractionatorTowerCatalog.IsAdvancedTower(__instance.itemId)
                || SetSelectedRecipeAndSync(factory, objectId, recipeId, manual: true))
            && SetRequireFullStackAndSync(factory, objectId, ReadRequireFullStack(__instance.parameters), manual: true);
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.CopiedTipText))]
    private static void BuildingParameters_CopiedTipText_Postfix(BuildingParameters __instance, ref string __result) {
        if (TryGetCopiedRecipe(__instance, out int recipeId)) {
            __result = "配方已复制".Translate() + GetRecipeName(recipeId);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.PastedTipText))]
    private static void BuildingParameters_PastedTipText_Postfix(BuildingParameters __instance, ref string __result) {
        if (TryGetCopiedRecipe(__instance, out int recipeId)) {
            __result = "配方已粘贴".Translate() + GetRecipeName(recipeId);
        }
    }

    private static string GetRecipeName(int recipeId) =>
        RecipeManager.GetRecipe(recipeId)?.DisplayName ?? "无".Translate();

    private static bool TryGetCopiedRecipe(BuildingParameters settings, out int recipeId) {
        recipeId = 0;
        return FractionatorTowerCatalog.IsAdvancedTower(settings.itemId)
            && FractionatorBlueprintParameters.TryRead(settings.parameters, ParameterMagic, ParameterVersion, out recipeId);
    }

    private static bool CanPasteSettings(BuildingParameters settings, PlanetFactory factory, int entityId,
        out int recipeId) {
        recipeId = 0;
        if (!TryGetFractionatorId(factory, entityId, out _)
            || factory.entityPool[entityId].protoId != settings.itemId) { return false; }
        if (FractionatorTowerCatalog.IsBasicTower(settings.itemId)) { return true; }
        if (!TryGetCopiedRecipe(settings, out recipeId)) { return false; }
        if (recipeId == 0) { return true; }
        WorldviewRecipe recipe = RecipeManager.GetRecipe(recipeId);
        return recipe?.IsAdvanced == true
            && recipe.RecipeType == FractionatorTowerCatalog.GetRecipeType(settings.itemId)
            && ResearchManager.IsContentUnlocked(recipe.StableId);
    }

    /// <summary>
    /// 生成蓝图时附加已建塔或预建筑的分馏设置。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BlueprintUtils), nameof(BlueprintUtils.GenerateBlueprintData))]
    private static void BlueprintUtils_GenerateBlueprintData_Postfix(BlueprintData _blueprintData,
        PlanetData _planet, int[] _objIds, int _objCount) {
        if (_blueprintData?.buildings == null || _planet?.factory == null || _objIds == null) {
            return;
        }
        int count = Math.Min(_objCount, Math.Min(_objIds.Length, _blueprintData.buildings.Length));
        for (int i = 0; i < count; i++) {
            if (_blueprintData.buildings[i] is not BlueprintBuilding building
                || !FractionatorTowerCatalog.IsActiveFractionator(building.itemId)) { continue; }
            PlanetFactory factory = _planet.factory;
            int objectId = _objIds[i];
            if (TryGetFractionatorId(factory, objectId, out int fractionatorId)) {
                building.parameters = WriteTowerParameters(factory, objectId, fractionatorId, building.parameters);
            } else if (objectId < 0 && objectId > -factory.prebuildPool.Length) {
                ref PrebuildData prebuild = ref factory.prebuildPool[-objectId];
                if (prebuild.id == -objectId && prebuild.protoId == building.itemId) {
                    building.parameters = FractionatorBlueprintParameters.Upsert(building.parameters,
                        StackOutputMagic, StackOutputVersion, ReadRequireFullStack(prebuild.parameters) ? 1 : 0);
                    if (FractionatorTowerCatalog.IsAdvancedTower(prebuild.protoId)
                        && FractionatorBlueprintParameters.TryRead(prebuild.parameters, ParameterMagic,
                            ParameterVersion, out int recipeId)) {
                        building.parameters = FractionatorBlueprintParameters.Upsert(building.parameters,
                            ParameterMagic, ParameterVersion, recipeId);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 实体创建后从预建筑参数恢复分馏设置。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.CreateEntityLogicComponents))]
    private static void PlanetFactory_CreateEntityLogicComponents_Postfix(PlanetFactory __instance,
        int entityId, PrefabDesc desc, int prebuildId) {
        if (prebuildId <= 0 || desc?.isFractionator != true
            || prebuildId >= __instance.prebuildPool.Length) {
            return;
        }
        ApplyParameters(__instance, entityId, __instance.prebuildPool[prebuildId].parameters, manual: false);
    }

    /// <summary>
    /// 原版完成蓝图覆盖后恢复同型塔的分馏设置，此时预览记录还可用。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.CreatePrebuilds))]
    private static void BuildTool_BlueprintPaste_CreatePrebuilds_Postfix(BuildTool_BlueprintPaste __instance) {
        PlanetFactory factory = __instance.factory;
        if (factory == null || __instance.bpPool == null) { return; }
        for (int i = 0; i < __instance.bpCursor; i++) {
            BuildPreview preview = __instance.bpPool[i];
            if (preview == null || preview.coverObjId <= 0 || preview.objId != preview.coverObjId
                || preview.willReconstructCover || preview.item == null
                || !TryGetFractionatorId(factory, preview.coverObjId, out _)
                || factory.entityPool[preview.coverObjId].protoId != preview.item.ID) { continue; }
            ApplyParameters(factory, preview.coverObjId, preview.parameters, manual: true);
        }
    }

    private static int[] WriteTowerParameters(PlanetFactory factory, int entityId, int fractionatorId, int[] parameters) {
        parameters = FractionatorBlueprintParameters.Upsert(parameters, StackOutputMagic, StackOutputVersion,
            GetRequireFullStack(factory, entityId) ? 1 : 0);
        if (FractionatorTowerCatalog.IsAdvancedTower(factory.entityPool[entityId].protoId)) {
            AdvancedFractionatorState state = AdvancedFractionatorRuntime.GetState(factory, fractionatorId);
            int recipeId = 0;
            if (state != null) { lock (state) { recipeId = state.SelectedRecipeId; } }
            parameters = FractionatorBlueprintParameters.Upsert(parameters, ParameterMagic, ParameterVersion, recipeId);
        }
        return parameters;
    }

    private static bool ReadRequireFullStack(int[] parameters) =>
        !FractionatorBlueprintParameters.TryRead(parameters, StackOutputMagic, StackOutputVersion, out int value)
        || value != 0;

    private static void ApplyParameters(PlanetFactory factory, int entityId, int[] parameters, bool manual) {
        if (FractionatorBlueprintParameters.TryRead(
                parameters, ParameterMagic, ParameterVersion, out int recipeId)) {
            SetSelectedRecipeAndSync(factory, entityId, recipeId, manual);
        }
        SetRequireFullStackAndSync(factory, entityId, ReadRequireFullStack(parameters), manual);
    }

    private static bool TryGetFractionatorId(PlanetFactory factory, int entityId, out int fractionatorId) {
        fractionatorId = 0;
        EntityData[] entities = factory?.entityPool;
        if (entities == null || entityId <= 0 || entityId >= entities.Length) { return false; }
        ref EntityData entity = ref entities[entityId];
        if (entity.id != entityId || entity.fractionatorId <= 0
            || !FractionatorTowerCatalog.IsActiveFractionator(entity.protoId)) { return false; }
        FractionatorComponent[] pool = factory.factorySystem?.fractionatorPool;
        if (pool == null || entity.fractionatorId >= pool.Length) { return false; }
        ref FractionatorComponent fractionator = ref pool[entity.fractionatorId];
        if (fractionator.id != entity.fractionatorId || fractionator.entityId != entityId) { return false; }
        fractionatorId = fractionator.id;
        return true;
    }

    private static PlanetFactory GetFactory(int planetId) {
        PlanetData planet = GameMain.data?.galaxy?.PlanetById(planetId);
        if (planet?.factory != null) {
            return planet.factory;
        }
        int index = planet?.factoryIndex ?? -1;
        return GameMain.data?.factories != null && index >= 0 && index < GameMain.data.factories.Length
            ? GameMain.data.factories[index]
            : null;
    }
}
