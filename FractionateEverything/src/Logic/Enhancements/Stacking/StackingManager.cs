using System;
using System.IO;
using FE.Logic.Fractionation.Fractionators;
using static FE.Utils.Utils;

namespace FE.Logic.Enhancements.Stacking;

/// <summary>
/// 分馏塔随物流集装科技从单层成长；首级六层研究完成后统一接管集装设备。
/// </summary>
public static class StackingManager {
    public const int LockedMaxStack = 1;
    public const int BaseUnlockedMaxStack = 4;
    public const int AbsoluteMaxStack = 20;
    private static readonly int[] SorterTechs = [
        T集装分拣器改良, T集装分拣器改良 + 1, T集装分拣器改良 + 2,
        T集装分拣器改良 + 3, T集装分拣器改良 + 4
    ];
    private static readonly int[] StationPilerTechs = [
        T运输站集装物流, T运输站集装物流 + 1, T运输站集装物流 + 2
    ];
    private static int configuredMaxStack = LockedMaxStack;
    private static volatile bool cachedIsUnlocked;
    private static volatile int cachedCurrentMaxStack = LockedMaxStack;
    private static int lastSyncedStack = -1;
    private static bool lastSyncedUnlocked;
    /// <summary>只有已完成首级六层科技才接管原版集装设备，制造设备的资格不触发接管（热路径读取已同步缓存）。</summary>
    public static bool IsUnlocked => cachedIsUnlocked;

    private static readonly int[] ResearchStacks = [6, 8, 12, 16, 20];
    internal static int[] FractionatorStackOptions => [1, 2, 3, BaseUnlockedMaxStack, .. ResearchStacks];

    /// <summary>已完成科技允许的最大层数。</summary>
    public static int ResearchMaxStack {
        get {
            GameHistoryData history = GameMain.history;
            if (history != null) {
                for (int i = ResearchStacks.Length - 1; i >= 0; i--) {
                    if (history.TechUnlocked(TFE分馏堆叠成长 + i + 1)) { return ResearchStacks[i]; }
                }
            }
            return StationResearchStack;
        }
    }

    /// <summary>分馏塔的基础层数取物流集装的已完成科技。</summary>
    public static int StationResearchStack {
        get {
            int stack = LockedMaxStack;
            GameHistoryData history = GameMain.history;
            if (history != null) {
                foreach (int techId in StationPilerTechs) {
                    if (history.TechUnlocked(techId)) { stack++; }
                }
            }
            return stack;
        }
    }

    public static int ConfiguredMaxStack {
        get => configuredMaxStack;
        set {
            int old = configuredMaxStack;
            configuredMaxStack = ClampConfiguredMaxStack(value);
            UpdateCachedRuntimeValues(out _, out _);
            if (configuredMaxStack != old) {
                RefreshStackDependents();
            }
        }
    }

    /// <summary>已同步的层数仍须满足实际研究资格，延迟快照不能提前授予高堆叠（热路径读取已同步缓存）。</summary>
    public static int CurrentMaxStack => cachedCurrentMaxStack;

    public static double CurrentVanillaRecipeTimeRatio => cachedIsUnlocked
        ? 4.0 / Math.Max(1, cachedCurrentMaxStack)
        : 1.0;

    public static volatile int CachedCompatibleMaxStack4 = BaseUnlockedMaxStack;
    public static volatile int CachedLabTransferLimit = 5;

    public static int GetFractionatorMaxStack() => cachedCurrentMaxStack;

    public static int GetLogisticStationMaxStack() => cachedIsUnlocked
        ? cachedCurrentMaxStack : GameMain.history?.stationPilerLevel ?? LockedMaxStack;

    public static int GetCompatibleMaxStack(int vanillaMaxStack) => cachedIsUnlocked
        ? Math.Max(vanillaMaxStack, cachedCurrentMaxStack) : vanillaMaxStack;

    public static void ApplyVanillaTechProtoOverrides() {
        RestoreVisibleTechs(SorterTechs);
        RestoreVisibleTechs(StationPilerTechs);
        // 第六级只开启双向运输，独立显示并由玩家研究，不属于堆叠数量成长。
        TechProto bidirectionalTech = LDB.techs.Select(T集装分拣器改良 + 5);
        if (IsStackOnlyTech(bidirectionalTech)) { bidirectionalTech.IsHiddenTech = false; }
    }

    private static void UpdateCachedRuntimeValues(out bool unlocked, out int stack) {
        int researchMax = ResearchMaxStack;
        unlocked = researchMax > BaseUnlockedMaxStack;
        stack = unlocked
            ? Math.Min(Math.Max(ResearchStacks[0], configuredMaxStack), researchMax)
            : StationResearchStack;
        // 先更新层数再发布解锁标记，保证无锁读取不会读到已解锁但层数仍为 1 的瞬态。
        cachedCurrentMaxStack = stack;
        int compatible4 = unlocked ? Math.Max(BaseUnlockedMaxStack, stack) : BaseUnlockedMaxStack;
        CachedCompatibleMaxStack4 = compatible4;
        CachedLabTransferLimit = Math.Max(5, (5 * compatible4 + 3) / 4);
        cachedIsUnlocked = unlocked;
    }

    public static void SyncRuntimeState() {
        UpdateCachedRuntimeValues(out bool unlocked, out int stack);
        if (GameMain.history != null && unlocked && stack > BaseUnlockedMaxStack) {
            SyncHistoryStackFields(stack);
        }

        if (stack != lastSyncedStack || unlocked != lastSyncedUnlocked) {
            lastSyncedStack = stack;
            lastSyncedUnlocked = unlocked;
            RefreshStackDependents();
        }
    }

    public static void Import(BinaryReader r) {
        r.ReadBlocks(
            ("ConfiguredMaxStack", br => { configuredMaxStack = ClampConfiguredMaxStack(br.ReadInt32()); })
        );
        UpdateCachedRuntimeValues(out _, out _);
        lastSyncedStack = -1;
        lastSyncedUnlocked = false;
    }

    public static void Export(BinaryWriter w) {
        w.WriteBlocks(
            ("ConfiguredMaxStack", bw => bw.Write(configuredMaxStack))
        );
    }

    public static void IntoOtherSave() {
        configuredMaxStack = LockedMaxStack;
        cachedIsUnlocked = false;
        cachedCurrentMaxStack = LockedMaxStack;
        CachedCompatibleMaxStack4 = BaseUnlockedMaxStack;
        CachedLabTransferLimit = 5;
        lastSyncedStack = -1;
        lastSyncedUnlocked = false;
        MonitorStackPatch.ClearWideSampleCaches();
    }

    private static int ClampConfiguredMaxStack(int stack) {
        for (int i = ResearchStacks.Length - 1; i >= 0; i--) {
            if (stack >= ResearchStacks[i]) { return ResearchStacks[i]; }
        }
        return Math.Max(LockedMaxStack, Math.Min(BaseUnlockedMaxStack, stack));
    }

    private static void RestoreVisibleTechs(int[] techIds) {
        foreach (int techId in techIds) {
            TechProto tech = LDB.techs.Select(techId);
            if (IsStackOnlyTech(tech)) { tech.IsHiddenTech = false; }
        }
    }

    /// <summary>只接管纯堆叠升级，防止相同编号被其他模组改作其他用途或附带额外奖励。</summary>
    /// <param name="tech">当前科技原型。</param>
    /// <returns>所有解锁效果均由统一堆叠系统负责时为true。</returns>
    private static bool IsStackOnlyTech(TechProto tech) => tech?.UnlockFunctions?.Length > 0
        && Array.TrueForAll(tech.UnlockFunctions, function => function is 29 or 39 or 40 or 41)
        && tech.UnlockRecipes.Length == 0 && tech.AddItems.Length == 0;

    private static void SyncHistoryStackFields(int stack) {
        GameHistoryData history = GameMain.history;
        bool bidirectional = history.inserterBidirectional || history.TechUnlocked(T集装分拣器改良 + 5);
        bool inserterChanged = history.inserterStackInput != stack
                               || history.inserterStackOutput != stack
                               || history.inserterBidirectional != bidirectional;
        if (inserterChanged) {
            history.inserterStackInput = stack;
            history.inserterStackOutput = stack;
            history.inserterBidirectional = bidirectional;
            GameMain.data?.OnInserterTechChange();
        }

        if (history.stationPilerLevel != stack) {
            history.stationPilerLevel = stack;
        }
    }

    private static void RefreshStackDependents() {
        ProcessManager.RefreshFractionatorRuntimeConfig();
        FractionatorManager.SetFractionatorCacheSize();
        FE.Logic.Enhancements.VanillaRecipes.VanillaRecipeManager.RefreshComputedTimes();
    }
}
