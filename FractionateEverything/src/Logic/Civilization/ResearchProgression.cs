using System;
using System.IO;
using System.Threading;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization.Relics;
using FE.Logic.Fractionation.Recipes;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>研究域的矩阵阶段恢复与分钟献祭状态。</summary>
public static partial class ResearchManager {
    private static readonly int[] StageMatrices = [I电磁矩阵, I能量矩阵, I结构矩阵, I信息矩阵, I引力矩阵, I宇宙矩阵];
    private static readonly int[] StageMemoryBudgets = [10, 40, 120, 300, 600, 1200];
    private static readonly int[] SampleBudgets = [100, 200, 300, 1000, 3000, 8000, 20000];
    /// <summary>源点阶段恢复的逐次成功概率；源点不损毁，失败继续流回。</summary>
    private const float MemoryAnalysisSuccessRatio = 0.02f;
    private static readonly long[] StageMemoryInputs = new long[6];
    // 从最近结束的分钟起，保存已按遗物折算的三次投入。
    private static readonly long[] RecentMinuteOfferings = new long[3];
    private static double effectiveMemoryOffering;
    private static bool sacrificeUnlocked;
    private static long memoryMinute = -1;
    private static long minuteMemoryCount;
    private static float memoryBoost;

    /// <summary>已经公开过源点阶段的最高矩阵阶段，用于跳过已覆盖的前缀。</summary>
    private static int discoveredStageCeiling;

    /// <summary>当前已取得研究资格的矩阵阶段，0 表示尚未解锁电磁矩阵。</summary>
    public static int CurrentMatrixStage => GetMatrixStage(GameMain.history);

    private static int GetMatrixStage(GameHistoryData history) {
        if (history == null) { return 0; }
        for (int i = StageMatrices.Length - 1; i >= 0; i--) {
            if (history.ItemUnlocked(StageMatrices[i])) { return i + 1; }
        }
        return 0;
    }

    /// <summary>三分钟有效献祭速率为三类高级塔提供的统一相对增益。</summary>
    public static float MemorySuccessBoost => Volatile.Read(ref memoryBoost);

    /// <summary>最近三个完整分钟的有效源点献祭速率，单位为份/分钟。</summary>
    public static double EffectiveMemoryOffering => Volatile.Read(ref effectiveMemoryOffering);

    /// <summary>最近三个完整分钟内按遗物折算的源点投入总数。</summary>
    public static decimal RecentMemoryOfferingTotal { get { lock (Sync) { return SumRecentMemoryOfferingsUnsafe(); } } }

    internal const int MaxMemoryBoostTier = 15;
    internal static float BoostForTier(int tier) => (float)(tier * 0.05d);

    /// <summary>当前源点献祭成功率增益档位，范围0～15。</summary>
    public static int MemoryBoostTier => Math.Min(MaxMemoryBoostTier, (int)Math.Round(MemorySuccessBoost / 0.05f));

    /// <summary>下一档所需的有效献祭速率，满档时为0。</summary>
    public static int NextMemoryTierRequirement => MemoryBoostTier >= MaxMemoryBoostTier ? 0 : (MemoryBoostTier + 1) * (MemoryBoostTier + 1);

    /// <summary>可触发传说领悟的最低有效献祭速率，单位为份/分钟。</summary>
    public const int LegendaryOfferingThreshold = 50;

    /// <summary>本分钟已实际投入的献祭源点数量。</summary>
    public static long CurrentMemoryOffering { get { lock (Sync) { return minuteMemoryCount; } } }

    /// <summary>《过剩的生命》是否已开放源点献祭和高级塔破译。</summary>
    public static bool SacrificeUnlocked => Volatile.Read(ref sacrificeUnlocked);

    /// <summary>阶段恢复内容身份，按序号取用避免热路径反复拼接字符串。</summary>
    private static readonly string[] StageContentIds =
        ["stage:1", "stage:2", "stage:3", "stage:4", "stage:5", "stage:6"];

    /// <summary>返回某矩阵阶段的稳定恢复内容身份。</summary>
    /// <param name="stage">矩阵阶段，1～6。</param>
    /// <returns>阶段恢复的稳定身份。</returns>
    public static string StageContentId(int stage) =>
        stage >= 1 && stage <= StageContentIds.Length ? StageContentIds[stage - 1] : $"stage:{stage}";

    /// <summary>返回阶段恢复所用矩阵的物品身份。</summary>
    /// <param name="stage">矩阵阶段，1～6。</param>
    /// <returns>矩阵物品身份。</returns>
    public static int GetStageMatrix(int stage) => StageMatrices[Math.Max(0, Math.Min(5, stage - 1))];

    /// <summary>返回阶段恢复的内部成功投入需求，不向玩家公开数量。</summary>
    /// <param name="stage">矩阵阶段，1～6。</param>
    /// <returns>完成恢复所需的成功源点数量。</returns>
    private static int GetStageMemoryBudget(int stage) => StageMemoryBudgets[Math.Max(0, Math.Min(5, stage - 1))];

    /// <summary>一次普通回收至少覆盖当前阶段恢复预算的一半；精良覆盖一份，珍贵覆盖两份。</summary>
    internal static int GetChallengeMemoryReward(int stage, int quality) =>
        Math.Max(10, GetStageMemoryBudget(stage) * (quality >= 3 ? 4 : quality == 2 ? 2 : 1) / 2);

    /// <summary>返回当前阶段的恢复比例，界面只公开进度，不公开内部投入需求。</summary>
    /// <param name="stage">矩阵阶段，1～6。</param>
    /// <returns>恢复比例，范围0～1。</returns>
    public static float GetStageRecoveryProgress(int stage) {
        lock (Sync) {
            int index = Math.Max(0, Math.Min(5, stage - 1));
            return UnlockedContents.Contains(StageContentId(stage)) ? 1f
                : Math.Min(1f, StageMemoryInputs[index] / (float)StageMemoryBudgets[index]);
        }
    }

    /// <summary>回收《过剩的生命》后，立即开放献祭和阶段破译席位。</summary>
    public static void UnlockSacrifice() {
        lock (Sync) {
            if (sacrificeUnlocked) { return; }
            Volatile.Write(ref sacrificeUnlocked, true);
            PublishAnalysisRuntimeSnapshotUnsafe();
            snapshotDirty = true;
        }
    }

    /// <summary>由物流地点恢复直接授予科技方向，不收取 Memory。</summary>
    /// <param name="contentId">物流科技的稳定内容身份。</param>
    public static void RecoverInfrastructure(string contentId) {
        lock (Sync) {
            if (contentId is GrowthTechnologyManager.PlanetaryInteractionTechnologyContentId
                or GrowthTechnologyManager.InterstellarInteractionTechnologyContentId) {
                UnlockWithoutReward(contentId);
                snapshotDirty = true;
            }
        }
    }

    /// <summary>按稀有内容自身的阶段取得样本预算，特质使用独立预算。</summary>
    /// <param name="contentId">配方或特质身份。</param>
    /// <returns>完成一份内容所需的期望成功投入数；流回和损毁不计入进度。</returns>
    public static int GetExpectedSampleCount(string contentId) {
        if (IsTraitContent(contentId)) { return 200; }
        int stage = ContentDefinitions.TryGetValue(contentId, out ResearchContentDefinition definition)
            ? definition.Tier : 0;
        return SampleBudgets[Math.Max(0, Math.Min(6, stage))];
    }

    /// <summary>每秒在主线程开放当前阶段的 Memory 解析资格。</summary>
    private static void RefreshStageResearch() {
        if (!ExplorationManager.FirstRelicClaimed) { return; }
        int stage = CurrentMatrixStage;
        if (stage <= discoveredStageCeiling) { return; }
        for (int current = 1; current <= stage; current++) {
            DiscoverContent(StageContentId(current), IFE记忆源点, false);
        }
        discoveredStageCeiling = stage;
    }

    /// <summary>取得最低未恢复且已开放的源点阶段，与解析窗口共用资格判断。</summary>
    /// <returns>矩阵阶段1～6；没有待恢复阶段时为0。</returns>
    private static int GetPendingMemoryStage() => GetPendingMemoryStage(CurrentMatrixStage);

    private static int GetPendingMemoryStage(int highest) {
        for (int stage = 1; stage <= highest; stage++) {
            if (!IsContentUnlocked(StageContentId(stage))) { return stage; }
        }
        return 0;
    }

    /// <summary>按概率恢复阶段资料，阶段完成后的多余成功源点回流。</summary>
    /// <param name="count">本批通过数量。</param>
    /// <param name="seed">分馏随机种子。</param>
    /// <param name="analysisSuccessCount">实际计入阶段进度或分钟献祭的源点数。</param>
    /// <returns>实际消耗的源点数；献祭只登记被处理的件数。</returns>
    private static int ProcessMemory(int count, ref uint seed, out int analysisSuccessCount) {
        analysisSuccessCount = 0;
        if (NebulaMultiplayerModAPI.IsClient) { return 0; }
        lock (Sync) {
            int stage = GetPendingMemoryStage();
            if (stage > 0) {
                long remaining = Math.Max(0L, GetStageMemoryBudget(stage) - StageMemoryInputs[stage - 1]);
                int successes = WorldviewRecipe.RollExpected(ref seed, count * (double)MemoryAnalysisSuccessRatio);
                analysisSuccessCount = (int)Math.Min(remaining, successes);
                StageMemoryInputs[stage - 1] += analysisSuccessCount;
                if (StageMemoryInputs[stage - 1] >= GetStageMemoryBudget(stage)) {
                    // 阶段内容没有实体原型奖励，完成后只开放本阶段科技资格。
                    _ = UnlockContent(StageContentId(stage));
                    QueueNotification("FE.ResearchProgression.StageRestored".Translate());
                }
                snapshotDirty |= analysisSuccessCount > 0;
                return analysisSuccessCount;
            }
            if (!SacrificeUnlocked) { return 0; }
            AdvanceMemoryMinute(GameMain.gameTick / 3600L);
            analysisSuccessCount = WorldviewRecipe.RollExpected(ref seed, count * AnalysisProcessingRatio);
            minuteMemoryCount = Math.Min(long.MaxValue - analysisSuccessCount, minuteMemoryCount) + analysisSuccessCount;
            snapshotDirty |= analysisSuccessCount > 0;
            return analysisSuccessCount;
        }
    }

    /// <summary>分钟切换时推进三分钟窗口，并为达标且实际有投入的刚结束分钟结算一次领悟。</summary>
    /// <param name="minute">当前游戏分钟。</param>
    private static void AdvanceMemoryMinute(long minute) {
        if (memoryMinute < 0) {
            memoryMinute = minute;
            return;
        }
        if (minute <= memoryMinute) { return; }

        long delta = minute - memoryMinute;
        double adjusted = Math.Round(minuteMemoryCount * RelicBonuses.MemoryOfferingMultiplier,
            MidpointRounding.AwayFromZero);
        PushMinuteOfferingUnsafe(adjusted >= long.MaxValue ? long.MaxValue : (long)adjusted);
        for (int i = 0; i < Math.Min(RecentMinuteOfferings.Length, delta - 1); i++) {
            PushMinuteOfferingUnsafe(0L);
        }
        minuteMemoryCount = 0;
        memoryMinute = minute;
        UpdateMemoryOfferingUnsafe();
        if (delta == 1 && SacrificeUnlocked && RecentMinuteOfferings[0] > 0
            && effectiveMemoryOffering >= LegendaryOfferingThreshold) {
            RecoverOfferingLegendaryUnsafe();
        }
        snapshotDirty = true;
    }

    private static void PushMinuteOfferingUnsafe(long count) {
        RecentMinuteOfferings[2] = RecentMinuteOfferings[1];
        RecentMinuteOfferings[1] = RecentMinuteOfferings[0];
        RecentMinuteOfferings[0] = count;
    }

    private static decimal SumRecentMemoryOfferingsUnsafe() =>
        (decimal)RecentMinuteOfferings[0] + RecentMinuteOfferings[1] + RecentMinuteOfferings[2];

    private static void UpdateMemoryOfferingUnsafe() {
        double effective = (double)SumRecentMemoryOfferingsUnsafe() / RecentMinuteOfferings.Length;
        Volatile.Write(ref effectiveMemoryOffering, effective);
        float boost = BoostForTier((int)Math.Min(MaxMemoryBoostTier, Math.Floor(Math.Sqrt(effective))));
        if (boost != MemorySuccessBoost) {
            Volatile.Write(ref memoryBoost, boost);
            FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
        }
    }

    /// <summary>写入任务资格、阶段累计投入和当前分钟窗口。</summary>
    /// <param name="writer">存档或主机快照输出。</param>
    private static void WriteProgression(BinaryWriter writer) {
        writer.WriteBlocks(
            ("SacrificeUnlocked", w => w.Write(sacrificeUnlocked)),
            ("MemoryMinute", w => w.Write(memoryMinute)),
            ("MinuteMemoryCount", w => w.Write(minuteMemoryCount)),
            ("MemoryBoost", w => w.Write(memoryBoost)),
            ("RecentMinuteOfferings", w => {
                for (int i = 0; i < RecentMinuteOfferings.Length; i++) { w.Write(RecentMinuteOfferings[i]); }
            }),
            ("StageMemoryInputs", w => w.WriteList(StageMatrices, (item, id) => {
                item.Write(id);
                item.Write(StageMemoryInputs[Array.IndexOf(StageMatrices, id)]);
            }))
        );
    }

    /// <summary>按独立字段和矩阵身份恢复成长状态，缺项保持默认值。</summary>
    private static void ReadProgression(BinaryReader reader) {
        ResetProgression();
        bool hasRecentOfferings = false;
        reader.ReadBlocks(
            ("SacrificeUnlocked", r => sacrificeUnlocked = r.ReadBoolean()),
            ("MemoryMinute", r => memoryMinute = r.ReadInt64()),
            ("MinuteMemoryCount", r => minuteMemoryCount = Math.Max(0L, r.ReadInt64())),
            ("MemoryBoost", r => {
                float boost = r.ReadSingle();
                memoryBoost = float.IsNaN(boost) ? 0f : Math.Max(0f, Math.Min(0.75f, boost));
            }),
            ("RecentMinuteOfferings", r => {
                long newest = Math.Max(0L, r.ReadInt64());
                long previous = Math.Max(0L, r.ReadInt64());
                long oldest = Math.Max(0L, r.ReadInt64());
                RecentMinuteOfferings[0] = newest;
                RecentMinuteOfferings[1] = previous;
                RecentMinuteOfferings[2] = oldest;
                hasRecentOfferings = true;
            }),
            ("StageMemoryInputs", r => r.ReadList(item => {
                int index = Array.IndexOf(StageMatrices, item.ReadInt32());
                long count = Math.Max(0L, item.ReadInt64());
                if (index >= 0) { StageMemoryInputs[index] = count; }
            }, 12000))
        );
        if (hasRecentOfferings) { UpdateMemoryOfferingUnsafe(); }
        else { RestoreOfferingFromBoostUnsafe(); }
    }

    /// <summary>读取已有的顺序布局成长块。</summary>
    private static void ReadLegacyProgression(BinaryReader reader) {
        sacrificeUnlocked = reader.ReadBoolean();
        memoryMinute = reader.ReadInt64();
        minuteMemoryCount = Math.Max(0L, reader.ReadInt64());
        float boost = reader.ReadSingle();
        memoryBoost = float.IsNaN(boost) ? 0f : Math.Max(0f, Math.Min(0.75f, boost));
        for (int i = 0; i < StageMemoryInputs.Length; i++) {
            StageMemoryInputs[i] = Math.Max(0L, reader.ReadInt64());
        }
        RestoreOfferingFromBoostUnsafe();
    }

    /// <summary>缺少分钟记录时，将档位最低速率补入三槽，保持已保存的档位。</summary>
    private static void RestoreOfferingFromBoostUnsafe() {
        int tier = MemoryBoostTier;
        RecentMinuteOfferings[0] = RecentMinuteOfferings[1] = RecentMinuteOfferings[2] = (long)tier * tier;
        UpdateMemoryOfferingUnsafe();
    }

    /// <summary>切档或导入前清空当前存档的成长状态。</summary>
    private static void ResetProgression() {
        discoveredStageCeiling = 0;
        matrixRecipeSignature = default;
        sacrificeUnlocked = false;
        memoryMinute = -1;
        minuteMemoryCount = 0;
        memoryBoost = 0;
        effectiveMemoryOffering = 0d;
        Array.Clear(RecentMinuteOfferings, 0, RecentMinuteOfferings.Length);
        Array.Clear(StageMemoryInputs, 0, StageMemoryInputs.Length);
    }
}
