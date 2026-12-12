using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using FE.Compatibility.Nebula;
using static FE.Utils.Utils;

namespace FE.Logic.DataCenter.Patches;

/// <summary>
/// 建造与沙盒临时背包消耗重定向补丁。
/// </summary>
public static class TemporaryPackageAccessPatch {
    private sealed class StampedItemCounter {
        private readonly int[] counts = new int[12000];
        private readonly int[] stamps = new int[12000];
        private int currentStamp = 1;

        public void Reset() {
            if (++currentStamp == 0) {
                Array.Clear(stamps, 0, stamps.Length);
                currentStamp = 1;
            }
        }

        public int Get(int itemId) => stamps[itemId] == currentStamp ? counts[itemId] : 0;

        public void Add(int itemId, int delta) {
            if (stamps[itemId] != currentStamp) {
                stamps[itemId] = currentStamp;
                counts[itemId] = delta;
            } else {
                counts[itemId] += delta;
            }
        }
    }

    /// <summary>机甲手搓预测独立临时消耗计数（O(1) 版本号清零，避免每帧 48KB Array.Clear）。</summary>
    private static readonly StampedItemCounter mechaForgeUsed = new();
    /// <summary>建造工具独立临时消耗计数，避免与手搓窗口互相清空污染。</summary>
    private static readonly StampedItemCounter buildToolUsed = new();

    /// <summary>
    /// 建筑师模式下建筑物品在临时背包检查中视为无限可用。
    /// </summary>
    private static bool IsArchitectModeBuilding(int itemId) {
        if (!PackageAccessRules.ArchitectMode) {
            return false;
        }
        ItemProto item = LDB.items.Select(itemId);
        return item != null && item.BuildMode != 0;
    }

    #region 机甲制造临时仓储（MechaForge._test_storage）

    /// <summary>
    /// 初始化临时背包已经消耗的物品数目
    /// </summary>
    [HarmonyPatch]
    private static class MechaForgeClearTestPackageUsedCountsPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(MechaForge), nameof(MechaForge.TryAddTask));
            yield return AccessTools.Method(typeof(MechaForge), nameof(MechaForge.TryTaskWithTestPackage));
        }

        [HarmonyPrefix]
        private static bool Prefix(MechaForge __instance) =>
            MechaForge_ClearTestPackageUsedCounts(__instance);
    }

    private static bool MechaForge_ClearTestPackageUsedCounts(MechaForge __instance) {
        mechaForgeUsed.Reset();
        return true;
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    [HarmonyTranspiler]
    [HarmonyPriority(Priority.High)]
    [HarmonyPatch(typeof(MechaForge), nameof(MechaForge.TryAddTaskIterate))]
    private static IEnumerable<CodeInstruction> TryTakeItem_Transpiler(IEnumerable<CodeInstruction> instructions) {
        try {
            // 替换 _test_storage.TakeItem(int itemId, int count, out int inc) 调用
            var method = AccessTools.Method(typeof(StorageComponent), nameof(StorageComponent.TakeItem),
                [typeof(int), typeof(int), typeof(int).MakeByRefType()]);
            var codeMacher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(TemporaryPackageAccessPatch), nameof(TryTakeItem))));
            return codeMacher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in TryTakeItem_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    private static int TryTakeItem(StorageComponent storage, int itemId, int count, out int inc) {
        inc = 0;
        if (itemId <= 0 || itemId >= 12000) {
            return 0;
        }
        if (IsArchitectModeBuilding(itemId)) {
            return count;
        }
        int used = mechaForgeUsed.Get(itemId);
        MaterialLeases.Ensure(itemId, (int)Math.Min(1000000L, (long)count + used));
        count = (int)Math.Max(0, Math.Min(count, PlayerInventoryAccess.GetItemTotalCount(itemId) - used));
        mechaForgeUsed.Add(itemId, count);
        return count;
    }

    #endregion

    #region 建造工具临时物品包（BuildTool.tmpPackage）

    /// <summary>
    /// 初始化临时背包已经消耗的物品数目
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(BuildTool), nameof(BuildTool._GameTick))]
    private static bool BuildTool_ClearTestPackageUsedCounts(BuildTool __instance) {
        if (!__instance.active) {
            return true;
        }
        buildToolUsed.Reset();
        return true;
    }

    /// <summary>
    /// 初始化临时背包已经消耗的物品数目
    /// </summary>
    [HarmonyPatch]
    private static class BuildToolBlueprintPasteClearTestPackageUsedCountsPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(BuildTool_BlueprintPaste),
                nameof(BuildTool_BlueprintPaste.CalculateReformData));
            yield return AccessTools.Method(typeof(BuildTool_BlueprintPaste),
                nameof(BuildTool_BlueprintPaste.DetermineReforms));
        }

        [HarmonyFinalizer]
        private static void Finalizer() => buildToolUsed.Reset();
    }

    /// <summary>
    /// 初始化临时背包已经消耗的物品数目
    /// </summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(BuildTool_Reform), nameof(BuildTool_Reform.GetNeedSandCountByInc))]
    private static bool BuildTool_Reform_ClearTestPackageUsedCounts(BuildTool_Reform __instance) {
        if (!__instance.active) {
            buildToolUsed.Reset();
        }
        return true;
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    [HarmonyPatch]
    private static class TryTakeTailItemsPatch {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(BuildTool_Addon), nameof(BuildTool_Addon.CheckBuildConditions));
            yield return AccessTools.Method(typeof(BuildTool_BlueprintPaste),
                nameof(BuildTool_BlueprintPaste.CalculateReformData));
            yield return AccessTools.Method(typeof(BuildTool_Click), nameof(BuildTool_Click.CheckBuildConditions));
            yield return AccessTools.Method(typeof(BuildTool_Inserter),
                nameof(BuildTool_Inserter.CheckBuildConditions));
            yield return AccessTools.Method(typeof(BuildTool_Path), nameof(BuildTool_Path.CheckBuildConditions));
            yield return AccessTools.Method(typeof(BuildTool_Reform),
                nameof(BuildTool_Reform.GetNeedSandCountByInc));
        }

        [HarmonyTranspiler]
        [HarmonyPriority(Priority.High)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            TryTakeTailItems_Transpiler(instructions);
    }

    private static IEnumerable<CodeInstruction> TryTakeTailItems_Transpiler(IEnumerable<CodeInstruction> instructions) {
        try {
            // 替换 BuildTool.tmpPackage.TakeTailItems(ref int itemId, ref int count, out int inc, bool useBan = false) 调用
            var method = AccessTools.Method(typeof(StorageComponent), nameof(StorageComponent.TakeTailItems),
                [typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(bool)]);
            var codeMacher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(TemporaryPackageAccessPatch), nameof(TryTakeTailItems))));
            return codeMacher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in TryTakeTailItems_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    private static void TryTakeTailItems(StorageComponent storage, ref int itemId, ref int count, out int inc,
        bool useBan = false) {
        inc = 0;
        if (itemId <= 0 || itemId >= 12000) {
            count = 0;
            return;
        }
        if (IsArchitectModeBuilding(itemId)) {
            return;
        }
        int used = buildToolUsed.Get(itemId);
        MaterialLeases.Ensure(itemId, (int)Math.Min(1000000L, (long)count + used));
        count = (int)Math.Max(0, Math.Min(count, PlayerInventoryAccess.GetItemTotalCount(itemId) - used));
        buildToolUsed.Add(itemId, count);
        if (count == 0) {
            itemId = 0;
        }
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    [HarmonyTranspiler]
    [HarmonyPriority(Priority.High)]
    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.DetermineReforms))]
    private static IEnumerable<CodeInstruction> TakeTailItemsWithIncTable_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        try {
            // 替换 BuildTool.tmpPackage.TakeTailItemsWithIncTable(int itemId, ref int count, out int inc, ref int[] incTable, bool useBan = false) 调用
            var method = AccessTools.Method(typeof(StorageComponent),
                nameof(StorageComponent.TakeTailItemsWithIncTable),
                [
                    typeof(int), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(),
                    typeof(int[]).MakeByRefType(), typeof(bool)
                ]);
            var codeMacher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Callvirt
                                       && i.operand.Equals(method)))
                .Repeat(matcher => matcher
                    .SetAndAdvance(OpCodes.Call,
                        AccessTools.Method(typeof(TemporaryPackageAccessPatch), nameof(TakeTailItemsWithIncTable))));
            return codeMacher.InstructionEnumeration();
        }
        catch (Exception ex) {
            LogError($"Error in TakeTailItemsWithIncTable_Transpiler: {ex}");
            return instructions;
        }
    }

    /// <summary>
    /// 从临时玩家背包获取物品时，返回正确的可用物品总数
    /// </summary>
    private static void TakeTailItemsWithIncTable(StorageComponent storage, int itemId, ref int count, out int inc,
        ref int[] incTable, bool useBan = false) {
        inc = 0;
        if (itemId <= 0 || itemId >= 12000) {
            count = 0;
            return;
        }
        if (incTable == null || incTable.Length <= 10) {
            incTable = new int[11];
        } else {
            Array.Clear(incTable, 0, incTable.Length);
        }
        if (IsArchitectModeBuilding(itemId)) {
            incTable[0] = count;
            return;
        }
        int used = buildToolUsed.Get(itemId);
        MaterialLeases.Ensure(itemId, (int)Math.Min(1000000L, (long)count + used));
        long totalCount = PlayerInventoryAccess.GetItemTotalCountAndInc(itemId, out long totalInc);
        count = (int)Math.Max(0, Math.Min(count, totalCount - used));
        if (count <= 0) {
            return;
        }
        buildToolUsed.Add(itemId, count);
        long n = totalCount;
        long m = totalInc;
        long takeInc = n > 0 ? split_inc(ref n, ref m, count) : 0L;
        int incLow = (int)(takeInc / count);
        int incHighCount = (int)(takeInc - count * incLow);
        int incLowCount = count - incHighCount;
        if (incLow > 10) {
            incLow = 10;
        }
        incTable[incLow] += incLowCount;
        inc += incLow * incLowCount;
        if (incLow + 1 > 10) {
            incTable[10] += incHighCount;
            inc += 10 * incHighCount;
        } else {
            incTable[incLow + 1] += incHighCount;
            inc += (incLow + 1) * incHighCount;
        }
        if (count > 0) {
            storage.lastFullItem = -1;
            storage.NotifyStorageChange();
        }
    }

    #endregion
}
