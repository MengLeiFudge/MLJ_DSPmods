using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BuildBarTool;
using CommonAPI.Patches;
using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Logic.DataCenter.Patches;

/// <summary>
/// 玩家物品数量查询重定向到统一库存访问的补丁。
/// </summary>
public static class ItemCountRedirectPatch {
    [ThreadStatic] private static bool requestingMaterials;
    //StorageComponent获取物品数目方法一览：
    //public int GetItemCount(int itemId)：player.package多处调用此方法
    //public int GetItemCount(int itemId, out int inc)：player.package不调用此方法

    /// <summary>
    /// 仅在实际执行补给/点击取料的方法期间开启客户端租约预申请，避免 12 个高频每帧 UI 刷新承担反射与 Finalizer 开销。
    /// </summary>
    [HarmonyPatch]
    private static class RequestingMaterialsPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(PlanetFactory),
                nameof(PlanetFactory.EntityAutoReplenishIfNeeded));
            yield return AccessTools.Method(typeof(PlanetFactory),
                nameof(PlanetFactory.StationAutoReplenishIfNeeded));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu.OnChildButtonClick));
            yield return AccessTools.Method(typeof(UIControlPanelObjectEntry),
                nameof(UIControlPanelObjectEntry.ReplenishItems));
            yield return AccessTools.Method(typeof(UISandboxMenu), nameof(UISandboxMenu.OnChildButtonClick));
            yield return AccessTools.Method(typeof(UITurretWindow),
                nameof(UITurretWindow.OnHandFillAmmoButtonClick));
            yield return AccessTools.Method(typeof(BuildBarToolPlugin),
                nameof(BuildBarToolPlugin.OnChildButtonClick));
        }

        [HarmonyPrefix]
        private static void Begin(out bool __state) {
            __state = requestingMaterials;
            requestingMaterials = true;
        }

        [HarmonyFinalizer]
        private static void End(bool __state) => requestingMaterials = __state;
    }

    /// <summary>
    /// 获取玩家持有的物品数目时，返回 背包+物流背包+Mod背包 的物品总数
    /// </summary>
    [HarmonyPatch]
    private static class GetItemCountPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(BuildTool_Reform), nameof(BuildTool_Reform.DoFlattenExecute));
            yield return AccessTools.Method(typeof(BuildTool_Reform), nameof(BuildTool_Reform.RemoveBasePit));
            yield return AccessTools.Method(typeof(PlanetFactory),
                nameof(PlanetFactory.EntityAutoReplenishIfNeeded));
            yield return AccessTools.Method(typeof(PlanetFactory),
                nameof(PlanetFactory.StationAutoReplenishIfNeeded));
            yield return AccessTools.Method(typeof(PlayerAction_Inspect), nameof(PlayerAction_Inspect.GameTick));
            yield return AccessTools.Method(typeof(UIBlueprintInspector),
                nameof(UIBlueprintInspector.SetComponentItem));
            yield return AccessTools.Method(typeof(UIBlueprintInspector), nameof(UIBlueprintInspector._OnUpdate));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu.OnChildButtonClick));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu.SetCurrentCategory));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu._OnUpdate));
            yield return AccessTools.Method(typeof(UIControlPanelObjectEntry),
                nameof(UIControlPanelObjectEntry.ReplenishItems));
            yield return AccessTools.Method(typeof(UIHandTip), nameof(UIHandTip._OnUpdate));
            yield return AccessTools.Method(typeof(UIItemup), nameof(UIItemup.Up));
            yield return AccessTools.Method(typeof(UIRemoveBasePitButton),
                nameof(UIRemoveBasePitButton._OnUpdate));
            yield return AccessTools.Method(typeof(UIReplicatorWindow), nameof(UIReplicatorWindow._OnUpdate));
            yield return AccessTools.Method(typeof(UISandboxMenu), nameof(UISandboxMenu.OnChildButtonClick));
            yield return AccessTools.Method(typeof(UITurretWindow),
                nameof(UITurretWindow.OnHandFillAmmoButtonClick));
        }

        [HarmonyTranspiler]
        [HarmonyPriority(Priority.High)]
        [HarmonyAfter(BuildToolOpt.GUID)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            GetItemCount_Transpiler(instructions);
    }

    public static IEnumerable<CodeInstruction> GetItemCount_Transpiler(IEnumerable<CodeInstruction> instructions) {
        try {
            // 替换 player.package.GetItemCount(int itemId) 调用
            var method = AccessTools.Method(typeof(StorageComponent), nameof(StorageComponent.GetItemCount),
                [typeof(int)]);
            var codeMatcher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(ItemCountRedirectPatch), nameof(GetItemCount))));
            return codeMatcher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in GetItemCount_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 获取玩家持有的物品数目时，返回 背包+物流背包+Mod背包 的物品总数
    /// </summary>
    private static int GetItemCount(StorageComponent storage, int itemId) {
        if (storage != GameMain.mainPlayer?.package) {
            return storage.GetItemCount(itemId);
        }
        if (PackageAccessRules.ArchitectMode) {
            ItemProto architectItem = LDB.items.Select(itemId);
            if (architectItem == null) {
                return 0;
            }
            if (architectItem.BuildMode != 0) {
                return 999;
            }
            if (requestingMaterials) { MaterialLeases.Ensure(itemId, Math.Max(1, architectItem.StackSize)); }
            return (int)Math.Min(int.MaxValue, PlayerInventoryAccess.GetItemTotalCount(itemId));
        }
        if (requestingMaterials) {
            ItemProto item = LDB.items.Select(itemId);
            if (item == null) {
                return 0;
            }
            MaterialLeases.Ensure(itemId, Math.Max(1, item.StackSize));
        } else if (itemId != I沙土 && !FE.Logic.Items.ItemManager.IsUploadableItem(itemId)) {
            return 0;
        }
        return (int)Math.Min(int.MaxValue, PlayerInventoryAccess.GetItemTotalCount(itemId));
    }

    /// <summary>
    /// 背包物品总数、快捷建造栏的相关修改也兼容BuildBarTool
    /// </summary>
    [HarmonyPatch]
    private static class BuildBarToolPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(BuildBarToolPlugin),
                nameof(BuildBarToolPlugin.UIBuildMenuSetCurrentCategoryPostPatch));
            yield return AccessTools.Method(typeof(BuildBarToolPlugin),
                nameof(BuildBarToolPlugin.UIBuildMenuOnUpdatePostPatch),
                [typeof(UIBuildMenu).MakeByRefType()]);
            yield return AccessTools.Method(typeof(BuildBarToolPlugin),
                nameof(BuildBarToolPlugin.OnChildButtonClick));
        }

        [HarmonyTranspiler]
        [HarmonyPriority(Priority.High)]
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            BuildBarTool_Transpiler(instructions, original);
    }

    private static IEnumerable<CodeInstruction> BuildBarTool_Transpiler(
        IEnumerable<CodeInstruction> instructions, MethodBase original) {
        try {
            // 禁用 BuildBarTool 对 deliveryPackage 的重复计数（统一由 GetItemCount 返回总库存）：
            // 将 DeliverySlotsTweaksCompat.enabled 读取直接替换为常量 false(0)，不依赖编译器生成的指令条数。
            var enabledField = AccessTools.Field(typeof(DeliverySlotsTweaksCompat), "enabled");
            int disabledChecks = 0;
            var codeMatcher = new CodeMatcher(instructions);
            if (enabledField != null) {
                codeMatcher.MatchForward(false, new CodeMatch(OpCodes.Ldsfld, enabledField))
                    .Repeat(matcher => {
                        disabledChecks++;
                        matcher.SetAndAdvance(OpCodes.Ldc_I4_0, null);
                    });
            }
            if (disabledChecks == 0) {
                LogWarning($"MethodBase {original}, DeliverySlotsTweaksCompat.enabled not found");
            }
            // 替换 player.package.GetItemCount(int itemId) 调用
            var method = AccessTools.Method(typeof(StorageComponent), nameof(StorageComponent.GetItemCount),
                [typeof(int)]);
            codeMatcher = new CodeMatcher(codeMatcher.InstructionEnumeration())
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(ItemCountRedirectPatch), nameof(GetItemCount))));
            // 替换 history.ItemUnlocked(int itemId) 调用
            method = AccessTools.Method(typeof(GameHistoryData), nameof(GameHistoryData.ItemUnlocked),
                [typeof(int)]);
            codeMatcher = new CodeMatcher(codeMatcher.InstructionEnumeration())
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(ItemCountRedirectPatch), nameof(ItemUnlocked))));
            return codeMatcher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in GetItemCount_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 某个建筑在所有背包的物品总数大于0时，无论是否已解锁，都在快捷建造栏、物品选择界面显示。
    /// </summary>
    [HarmonyPatch]
    private static class ItemUnlockedPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu.OnChildButtonClick));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu.SetCurrentCategory));
            yield return AccessTools.Method(typeof(UIBuildMenu), nameof(UIBuildMenu._OnUpdate));
            yield return AccessTools.Method(typeof(UIItemPicker_Patch), nameof(UIItemPicker_Patch.CheckItem));
            yield return AccessTools.Method(typeof(BuildBarToolPlugin),
                nameof(BuildBarToolPlugin.UIBuildMenuOnUpdatePostPatch),
                [typeof(UIFunctionPanel).MakeByRefType()]);
        }

        [HarmonyTranspiler]
        [HarmonyPriority(Priority.High)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ItemUnlocked_Transpiler(instructions);
    }

    private static IEnumerable<CodeInstruction> ItemUnlocked_Transpiler(IEnumerable<CodeInstruction> instructions) {
        try {
            // 替换 history.ItemUnlocked(int itemId) 调用
            var method = AccessTools.Method(typeof(GameHistoryData), nameof(GameHistoryData.ItemUnlocked),
                [typeof(int)]);
            var codeMatcher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(ItemCountRedirectPatch), nameof(ItemUnlocked))));
            return codeMatcher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in ItemUnlocked_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 某个建筑在所有背包的物品总数大于0时，无论是否已解锁，都在快捷建造栏、物品选择界面显示。
    /// </summary>
    private static bool ItemUnlocked(GameHistoryData history, int itemId) {
        return history.ItemUnlocked(itemId) || PlayerInventoryAccess.HasAnyItem(itemId);
    }

    /// <summary>
    /// 修正建造可用的物品数目
    /// </summary>
    [HarmonyTranspiler]
    [HarmonyPriority(Priority.High)]
    [HarmonyPatch(typeof(ConstructionModuleComponent), nameof(ConstructionModuleComponent.PlaceItems))]
    private static IEnumerable<CodeInstruction> PlaceItems_Transpiler(IEnumerable<CodeInstruction> instructions) {
        try {
            var codeMatcher = new CodeMatcher(instructions);
            /*
            if (this.entityId == 0)
            {
                StorageComponent package = player.package;
                for (int i = 0; i < package.size; i++) {
                    ...
                    num += count;
                }
                AddConstructableCountsInStorage(this, player, ref num); // 在此插入方法
            }
            else if (this.entityId > 0)
            {
                ...
            */
            codeMatcher.MatchForward(false,
                    new CodeMatch(OpCodes.Br),
                    new CodeMatch(OpCodes.Ldarg_0),
                    new CodeMatch(OpCodes.Ldfld,
                        AccessTools.Field(typeof(ConstructionModuleComponent),
                            nameof(ConstructionModuleComponent.entityId))),
                    new CodeMatch(OpCodes.Ldc_I4_0),
                    new CodeMatch(OpCodes.Ble)
                )
                .Insert(
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldarg_2),
                    new CodeInstruction(OpCodes.Ldloca_S, (byte)0),// 循环内执行 num += count
                    new CodeInstruction(OpCodes.Call,
                        AccessTools.Method(typeof(ItemCountRedirectPatch), nameof(AddConstructableCountsInStorage)))
                );
            return codeMatcher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in PlaceItems_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 修正建造可用的物品数目；保留原版已统计的背包计数，增量叠加物流背包与亚空间库存并防止 32 位总数溢出。
    /// </summary>
    private static void AddConstructableCountsInStorage(ConstructionModuleComponent _this, Player player,
        ref int num) {
        int[] constructableIds = ItemProto.constructableIds;
        int[] indiceById = ItemProto.constructableIndiceById;
        if (constructableIds == null || indiceById == null) {
            return;
        }

        if (PackageAccessRules.ArchitectMode) {
            for (int i = 0; i < constructableIds.Length; i++) {
                _this.constructableCountsInStorage[i].haveCount = 999;
            }
            num = constructableIds.Length > 0 ? 1 : 0;
            return;
        }

        bool hasAny = num > 0;
        if (player?.deliveryPackage is { unlocked: true, grids: not null }) {
            DeliveryPackage.GRID[] grids = player.deliveryPackage.grids;
            for (int i = 0; i < grids.Length; i++) {
                int count = grids[i].count;
                if (count <= 0) {
                    continue;
                }
                int itemId = grids[i].itemId;
                if ((uint)itemId >= (uint)indiceById.Length) {
                    continue;
                }
                int index = indiceById[itemId];
                if (index < 0) {
                    continue;
                }
                long merged = (long)_this.constructableCountsInStorage[index].haveCount + count;
                _this.constructableCountsInStorage[index].haveCount = merged >= int.MaxValue ? int.MaxValue : (int)merged;
                hasAny = true;
            }
        }

        if (PackageAccessRules.TechItemInteractionUnlocked) {
            if (NebulaMultiplayerModAPI.IsClient) {
                for (int i = 0; i < constructableIds.Length; i++) {
                    long leaseCount = MaterialLeases.Count(constructableIds[i], out _);
                    if (leaseCount <= 0) {
                        continue;
                    }
                    long merged = (long)_this.constructableCountsInStorage[i].haveCount + leaseCount;
                    _this.constructableCountsInStorage[i].haveCount = merged >= int.MaxValue ? int.MaxValue : (int)merged;
                    hasAny = true;
                }
            } else {
                lock (DataCenterInventory.centerItemCount) {
                    long[] counts = DataCenterInventory.centerItemCount;
                    for (int i = 0; i < constructableIds.Length; i++) {
                        int itemId = constructableIds[i];
                        if ((uint)itemId >= (uint)counts.Length) {
                            continue;
                        }
                        long stored = counts[itemId];
                        if (stored <= 0) {
                            continue;
                        }
                        long merged = (long)_this.constructableCountsInStorage[i].haveCount + stored;
                        _this.constructableCountsInStorage[i].haveCount = merged >= int.MaxValue ? int.MaxValue : (int)merged;
                        hasAny = true;
                    }
                }
            }
        }

        // 原版后续仅判断 if (num <= 0) return;，返回 1/0 避免多物品累加触发 int 溢出回绕为负。
        num = hasAny ? 1 : 0;
    }
}
