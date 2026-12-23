using DSPCore;
using HarmonyLib;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Fractionation.Recipes;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>
/// 分馏塔配方与满堆输出设置的复制粘贴、蓝图参数和联机命令入口。
/// </summary>
public static class AdvancedRecipeSelectionSync {
    private const string FractionatorBlueprintBlockId = "fe.fractionator";
    private const int ParameterVersion = 1;
    private const int ParameterLength = 3;

    private static int lastCopiedItemId;
    private static int lastCopiedRecipeId;
    private static int lastPastedItemId;
    private static int lastPastedRecipeId;

    /// <summary>向 DSPCore 注册分馏塔蓝图参数块。</summary>
    internal static void RegisterBlueprints(ModContext mod) {
        mod.RegisterBlueprint(FractionatorBlueprintBlockId,
            CopyTowerParameters,
            PasteTowerParameters,
            options => {
                options.CanPaste = CanPasteTowerParameters;
                options.ApplyPrebuild = ApplyPrebuildTowerParameters;
            });
    }

    /// <summary>
    /// 设置选定配方，并在本地手动操作时同步建筑设置。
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
        if (manual && NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsOthers()) {
            int buildingId = factory.entityPool[entityId].protoId;
            NebulaMultiplayerModAPI.SendBuildingChange(buildingId, 2, factory.planetId, entityId, recipeId);
        }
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
        if (manual && NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsOthers()) {
            NebulaMultiplayerModAPI.SendBuildingChange(buildingId, 3, factory.planetId, entityId, requireFullStack ? 1 : 0);
        }
        return true;
    }

    /// <summary>按收到的行星与实体身份应用满堆输出设置。</summary>
    public static bool ApplyRequireFullStackPacket(int planetId, int entityId, bool requireFullStack) =>
        SetRequireFullStackAndSync(GetFactory(planetId), entityId, requireFullStack, manual: false);

    private static int[] CopyTowerParameters(PlanetFactory factory, int objectId) {
        if (objectId <= 0 || !TryGetFractionatorId(factory, objectId, out int fractionatorId)) {
            return null;
        }
        int protoId = factory.entityPool[objectId].protoId;
        int requireFullStack = GetRequireFullStack(factory, objectId) ? 1 : 0;
        int recipeId = 0;
        if (FractionatorTowerCatalog.IsAdvancedTower(protoId)) {
            AdvancedFractionatorState state = AdvancedFractionatorRuntime.GetState(factory, fractionatorId);
            if (state != null) { lock (state) { recipeId = state.SelectedRecipeId; } }
            lastCopiedItemId = protoId;
            lastCopiedRecipeId = recipeId;
        }
        return [ParameterVersion, requireFullStack, recipeId];
    }

    private static bool TryParseTowerParameters(int[] data, out bool requireFullStack, out int recipeId) {
        requireFullStack = true;
        recipeId = 0;
        if (data == null || data.Length != ParameterLength || data[0] != ParameterVersion || data[1] is not (0 or 1)) {
            return false;
        }
        requireFullStack = data[1] != 0;
        recipeId = data[2];
        return true;
    }

    private static bool CanPasteTowerParameters(PlanetFactory factory, int entityId, int[] data) {
        if (!TryParseTowerParameters(data, out _, out int recipeId)
            || !TryGetFractionatorId(factory, entityId, out _)) {
            return false;
        }
        int protoId = factory.entityPool[entityId].protoId;
        if (FractionatorTowerCatalog.IsBasicTower(protoId)) { return recipeId == 0; }
        if (recipeId == 0) { return true; }
        WorldviewRecipe recipe = RecipeManager.GetRecipe(recipeId);
        return recipe?.IsAdvanced == true
            && recipe.RecipeType == FractionatorTowerCatalog.GetRecipeType(protoId)
            && ResearchManager.IsContentUnlocked(recipe.StableId);
    }

    private static void PasteTowerParameters(PlanetFactory factory, int entityId, int[] data) =>
        ApplyTowerParameters(factory, entityId, data, manual: true);

    private static void ApplyPrebuildTowerParameters(PlanetFactory factory, int entityId, int[] data) =>
        ApplyTowerParameters(factory, entityId, data, manual: false);

    private static void ApplyTowerParameters(PlanetFactory factory, int entityId, int[] data, bool manual) {
        if (!TryParseTowerParameters(data, out bool requireFullStack, out int recipeId)
            || !TryGetFractionatorId(factory, entityId, out _)) {
            return;
        }
        int protoId = factory.entityPool[entityId].protoId;
        if (FractionatorTowerCatalog.IsAdvancedTower(protoId)) {
            SetSelectedRecipeAndSync(factory, entityId, recipeId, manual);
            if (manual) {
                lastPastedItemId = protoId;
                lastPastedRecipeId = recipeId;
            }
        }
        SetRequireFullStackAndSync(factory, entityId, requireFullStack, manual);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.CopiedTipText))]
    private static void BuildingParameters_CopiedTipText_Postfix(BuildingParameters __instance, ref string __result) {
        if (FractionatorTowerCatalog.IsAdvancedTower(__instance.itemId) && __instance.itemId == lastCopiedItemId) {
            __result = "配方已复制".Translate() + GetRecipeName(lastCopiedRecipeId);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.PastedTipText))]
    private static void BuildingParameters_PastedTipText_Postfix(BuildingParameters __instance, ref string __result) {
        if (FractionatorTowerCatalog.IsAdvancedTower(__instance.itemId) && __instance.itemId == lastPastedItemId) {
            __result = "配方已粘贴".Translate() + GetRecipeName(lastPastedRecipeId);
        }
    }

    private static string GetRecipeName(int recipeId) =>
        RecipeManager.GetRecipe(recipeId)?.DisplayName ?? "无".Translate();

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
