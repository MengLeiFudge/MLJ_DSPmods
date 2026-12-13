using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FE.Compatibility.Nebula;
using FE.Logic.DataCenter;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Fractionation.Recipes;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>研究域的分级恢复、残页、实物样本发现与电路板制样入口。</summary>
public static partial class ResearchManager {
    /// <summary>纯消耗入口每件经过时被吃掉的概率，未选中部分保留增产点侧流。</summary>
    private const double AnalysisProcessingRatio = 0.08d;
    /// <summary>残片被吃掉后产生一份成果的概率，平均每份实际消费50件。</summary>
    private const double OfferingYieldRatio = 0.02d;
    /// <summary>蓝至白矩阵平均实际消耗这些件数才能换得一份源点。</summary>
    private static readonly int[] MatrixMemoryBudgets = [100, 60, 40, 25, 15, 10];
    /// <summary>电路板每件经过时成功制取一件样本的概率。</summary>
    private const float PreparationSuccessRatio = 0.01f;
    /// <summary>电路板每件经过时无成果损毁的概率，与制样成功互斥。</summary>
    private const float PreparationDestroyRatio = 0.03f;
    /// <summary>研究锁内登记、主线程在锁外入库的原型奖励。</summary>
    private static readonly Queue<int> PendingPrototypeRewards = [];
    /// <summary>按唯一实物样本建立稀有配方目录，供稳定实体产物架构使用。</summary>
    private static IReadOnlyDictionary<int, IReadOnlyList<WorldviewRecipe>> SampleRecipes => catalog.SampleRecipes;
    /// <summary>电路板可制样的置换配方目录；阶段和完成状态在使用时检查。</summary>
    private static IReadOnlyList<WorldviewRecipe> preparationRecipes => catalog.PreparationRecipes;
    /// <summary>待制样候选缓存；按研究快照版本与矩阵阶段失效，目录重建和读档无需单独清理。</summary>
    private sealed class PreparationCandidates(long version, int stage, WorldviewRecipe[] recipes) {
        public readonly long Version = version;
        public readonly int Stage = stage;
        public readonly WorldviewRecipe[] Recipes = recipes;
    }
    private static PreparationCandidates preparationCandidates = new(-1, -1, Array.Empty<WorldviewRecipe>());

    /// <summary>读取当前快照与阶段下尚未恢复的置换配方，顺序与目录一致。</summary>
    /// <param name="snapshot">本次判断使用的研究快照。</param>
    /// <param name="stage">已取得资格的矩阵阶段。</param>
    /// <returns>可直接按序号抽取的候选配方。</returns>
    private static WorldviewRecipe[] GetPendingPreparationRecipesUnsafe(AnalysisRuntimeSnapshot snapshot, int stage) {
        PreparationCandidates cached = Volatile.Read(ref preparationCandidates);
        if (cached.Version == snapshot.Version && cached.Stage == stage) { return cached.Recipes; }
        lock (Sync) {
            cached = preparationCandidates;
            if (cached.Version == snapshot.Version && cached.Stage == stage) { return cached.Recipes; }
            WorldviewRecipe[] recipes = preparationRecipes
                .Where(recipe => recipe.ResearchStage <= stage && !snapshot.UnlockedContents.Contains(recipe.StableId))
                .ToArray();
            Volatile.Write(ref preparationCandidates, new PreparationCandidates(snapshot.Version, stage, recipes));
            return recipes;
        }
    }

    /// <summary>判断内容是否可通过普通样本入口发现；塔体特质使用独立破译席位。</summary>
    /// <param name="contentId">配方、特质或阶段身份。</param>
    /// <returns>是否允许样本解析。</returns>
    private static bool IsSampleContent(string contentId) {
        WorldviewRecipe recipe = RecipeManager.GetRecipe(contentId);
        return recipe == null ? !IsRecoveredPageId(contentId) && !IsTraitContent(contentId)
            : recipe.UnlockTier == RecipeUnlockTier.Rare;
    }

    /// <summary>普通配方恢复的最近一次签名：目录实例、阶段与首矩阵生产状态。</summary>
    private static (ResearchCatalog Catalog, int Stage, bool Produced) matrixRecipeSignature;

    /// <summary>登记解锁并更新研究池，调用方在批末统一发布配方与快照。</summary>
    /// <param name="contentId">待解锁内容的稳定身份。</param>
    /// <returns>本次是否新解锁。</returns>
    private static bool UnlockContentBatchUnsafe(string contentId) {
        if (!ContentDefinitions.ContainsKey(contentId) || !UnlockedContents.Add(contentId)) { return false; }
        discoveredContentCount++;
        ExploredContents.Remove(contentId);
        ExploredContentDirections.Remove(contentId);
        RemoveUnlockedContentFromPoolsUnsafe(contentId);
        return true;
    }

    /// <summary>在同一批登记已破译塔的反向繁育及三塔归源，沿用既有特质进度。</summary>
    private static bool SyncTowerDecodingRecipesUnsafe(bool notify) {
        bool changed = false;
        foreach (var (itemId, contentId, _) in ResearchCatalog.TowerTraits) {
            if (UnlockedContents.Contains(contentId)) {
                changed |= UnlockContentBatchUnsafe($"interaction-breed:{itemId}");
            }
        }
        if (GetDecodedAdvancedTowerCountUnsafe() == ResearchCatalog.TowerTraits.Count
            && RecipeManager.GetRecipe(TowerConvergenceRecipeId) is WorldviewRecipe convergence
            && UnlockContentBatchUnsafe(convergence.StableId)) {
            changed = true;
            if (notify) { QueueNotification(string.Format("解析发现：{0}".Translate(), convergence.DisplayName)); }
        }
        return changed;
    }

    /// <summary>按已经完成的矩阵科技恢复普通配方；培育还等待第一枚矩阵实际生产。</summary>
    private static void RefreshMatrixRecipes() {
        if (!ExplorationManager.FirstRelicClaimed) { return; }
        bool produced = ExplorationManager.HasProducedFirstMatrix();
        int stage = CurrentMatrixStage;
        ResearchCatalog currentCatalog = catalog;
        if (matrixRecipeSignature.Catalog == currentCatalog && matrixRecipeSignature.Stage == stage
            && matrixRecipeSignature.Produced == produced) { return; }
        bool recordHintQueued = false;
        List<string> notifications = null;
        lock (Sync) {
            matrixRecipeSignature = (currentCatalog, stage, produced);
            foreach (WorldviewRecipe recipe in RecipeManager.WorldviewRecipes) {
                if (recipe.UnlockTier != RecipeUnlockTier.Common || UnlockedContents.Contains(recipe.StableId)
                    || stage < Math.Max(1, recipe.ResearchStage)
                    || recipe.Kind == WorldviewRecipeKind.TowerCultivation && !produced) { continue; }
                // 普通恢复不发高级原型；第一批交互塔仍由矩阵主线提供。
                if (!UnlockContentBatchUnsafe(recipe.StableId)) { continue; }
                string notification = string.Format("FE.Research.CommonRecovered".Translate(), recipe.DisplayName);
                if (recipe.Kind == WorldviewRecipeKind.TowerCultivation && !recordHintQueued) {
                    notification += "\n" + "FE.CultivationRecord.ReadHint".Translate();
                    recordHintQueued = true;
                }
                notifications ??= new List<string>();
                notifications.Add(notification);
            }
            bool decodingRecipesChanged = SyncTowerDecodingRecipesUnsafe(notify: false);
            if (notifications != null || decodingRecipesChanged) {
                // 整批只在末尾重建一次候选池、配方可用性与界面快照。
                ClearCompletedDirectionProgress();
                RebuildRecipeAvailability();
                PublishAnalysisRuntimeSnapshotUnsafe();
                snapshotDirty = true;
                if (notifications != null) {
                    foreach (string notification in notifications) { QueueNotification(notification); }
                }
            }
        }
    }

    /// <summary>识别百科残页的固定内容身份，旧记录和联机提示共用。</summary>
    /// <param name="contentId">待检查身份。</param>
    /// <returns>是否为三份百科残页之一。</returns>
    public static bool IsRecoveredPageId(string contentId) => contentId is "encyclopedia:1" or "encyclopedia:2" or "encyclopedia:3";

    /// <summary>从高级地点恢复一份百科残页，补全后恢复当前阶段的一项传说配方。</summary>
    /// <param name="seed">探索随机种子。</param>
    /// <param name="contentId">本次实际恢复的稳定身份，写入回收档案。</param>
    /// <returns>本次是否取得残页或传说内容。</returns>
    public static bool TryRecoverPage(ref uint seed, out string contentId) {
        contentId = null;
        if (NebulaMultiplayerModAPI.IsClient) { return false; }
        int towerId = 0;
        lock (Sync) {
            if (TryRecoverEncyclopediaPageUnsafe(out contentId)) { return true; }
            WorldviewRecipe[] recipes = GetPendingLegendaryRecipesUnsafe();
            if (recipes.Length == 0) { return false; }
            int index = Math.Min(recipes.Length - 1, (int)(GetRandDouble(ref seed) * recipes.Length));
            contentId = recipes[index].StableId;
            towerId = UnlockContent(contentId);
        }
        if (towerId > 0) { DataCenterInventory.AddExplorationReward(towerId, 1); }
        return true;
    }

    private static bool TryRecoverEncyclopediaPageUnsafe(out string contentId) {
        for (int i = 1; i <= 3; i++) {
            string id = $"encyclopedia:{i}";
            if (UnlockedContents.Contains(id)) { continue; }
            UnlockWithoutReward(id);
            snapshotDirty = true;
            contentId = id;
            return true;
        }
        contentId = null;
        return false;
    }

    /// <summary>读取研究锁内当前阶段尚未恢复的传说配方，顺序固定。</summary>
    /// <returns>可由残页或完整分钟献祭恢复的配方。</returns>
    private static WorldviewRecipe[] GetPendingLegendaryRecipesUnsafe() => RecipeManager.WorldviewRecipes
        .Where(recipe => recipe.StableId.StartsWith("mineral-memory:", StringComparison.Ordinal)
            && recipe.ResearchStage <= CurrentMatrixStage && !UnlockedContents.Contains(recipe.StableId))
        .OrderBy(recipe => recipe.PersistentId).ToArray();

    /// <summary>完整分钟献祭达到门槛时恢复一项传说，原型待锁外发放。</summary>
    private static void RecoverOfferingLegendaryUnsafe() {
        if (TryRecoverEncyclopediaPageUnsafe(out _)) {
            QueueNotification(string.Format("解析发现：{0}".Translate(), "FE.Encyclopedia.Title".Translate()));
            return;
        }
        WorldviewRecipe recipe = GetPendingLegendaryRecipesUnsafe().FirstOrDefault();
        if (recipe == null) { return; }
        int towerId = UnlockContent(recipe.StableId);
        if (towerId > 0) {
            PendingPrototypeRewards.Enqueue(towerId);
            mainThreadNotificationsPending = true;
        }
    }

    /// <summary>仅快照中有可解析候选的样本参与研究，包括有空席位的未破译高级塔。</summary>
    /// <param name="itemId">实物样本身份。</param>
    /// <param name="snapshot">本次查询使用的研究快照。</param>
    /// <returns>是否允许抽取研究成功和损毁结果。</returns>
    private static bool CanResearchSample(int itemId, AnalysisRuntimeSnapshot snapshot) =>
        snapshot.CandidatesByItemId.ContainsKey(itemId);

    /// <summary>查询红矩阵资格起可用的置换制样候选，不公开未知配方身份。</summary>
    /// <param name="sampleId">0统计全部，非0只统计指定实物样本。</param>
    /// <returns>当前可制取的候选数，全部恢复后为0。</returns>
    public static int GetPreparationCount(int sampleId = 0) {
        int stage = CurrentMatrixStage;
        if (stage < 2) { return 0; }
        WorldviewRecipe[] recipes = GetPendingPreparationRecipesUnsafe(
            Volatile.Read(ref analysisRuntimeSnapshot), stage);
        if (sampleId == 0) { return recipes.Length; }
        int count = 0;
        foreach (WorldviewRecipe recipe in recipes) {
            if (recipe.AnalysisItemId == sampleId) { count++; }
        }
        return count;
    }

    /// <summary>电路板按互斥成功与损毁结果制样，同批样本共用一次等概率候选选择。</summary>
    /// <param name="count">本批经过的电路板件数。</param>
    /// <param name="seed">该塔随机种子。</param>
    /// <returns>实际消费和实体样本；未处理部分由运行器保留增产点侧流。</returns>
    private static AnalysisBatchResult ProcessPreparationBatch(int count, ref uint seed) {
        lock (Sync) {
            int stage = CurrentMatrixStage;
            if (stage < 2) { return default; }
            WorldviewRecipe[] candidates = GetPendingPreparationRecipesUnsafe(analysisRuntimeSnapshot, stage);
            if (candidates.Length == 0) { return default; }
            var (successCount, destroyedCount) = RollAnalysisCounts(count,
                PreparationSuccessRatio, PreparationDestroyRatio, ref seed);
            if (successCount == 0) { return new(destroyedCount); }
            int index = Math.Min(candidates.Length - 1, (int)(GetRandDouble(ref seed) * candidates.Length));
            WorldviewRecipe recipe = candidates[index];
            DiscoverContent(recipe.StableId, recipe.AnalysisItemId);
            return new(successCount + destroyedCount, successCount, recipe.AnalysisItemId, successCount);
        }
    }

    /// <summary>读取指定矩阵被吃掉后换得一份源点的概率，运行与窗口使用同一档位表。</summary>
    /// <param name="itemId">蓝至白六种主线矩阵之一。</param>
    /// <returns>处理后的源点产率，非主线矩阵为0。</returns>
    public static float GetMatrixMemoryRatio(int itemId) {
        int stage = Array.IndexOf(StageMatrices, itemId);
        return stage < 0 ? 0f : 1f / MatrixMemoryBudgets[stage];
    }

    /// <summary>返回解析入口全部潜在实体产物，目录不随研究或临时模式改变。</summary>
    /// <param name="itemId">输入物品身份。</param>
    /// <returns>去重的样本返还、制样或源点身份，供稳定缓存架构使用。</returns>
    public static int[] GetAnalysisProductIds(int itemId) {
        HashSet<int> ids = [];
        bool tower = FractionatorTowerCatalog.IsAdvancedTower(itemId);
        if (SampleRecipes.ContainsKey(itemId) || tower) { ids.Add(itemId); }
        if (Array.IndexOf(StageMatrices, itemId) >= 0) { ids.Add(IFE记忆源点); }
        if (itemId == I电路板) {
            foreach (WorldviewRecipe recipe in preparationRecipes) { ids.Add(recipe.AnalysisItemId); }
        }
        return ids.OrderBy(id => id).ToArray();
    }
}
