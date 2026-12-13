using System.Collections.Generic;
using System.IO;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization.Monument;
using FE.Logic.Civilization.Relics;
using FE.Logic.DataCenter;
using FE.Logic.Fractionation.Recipes;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>
/// 汇总随机研究、探索信号和确定性成长科技的生命周期。
/// </summary>
public static class CivilizationModule {
    private static readonly object NotificationSync = new();
    private static volatile Queue<string> pendingNotifications;
    /// <summary>已结算的回收结果，在主线程逐条显示；由 NotificationSync 保护。</summary>
    private static readonly Queue<ExplorationMark> PendingRecoveries = [];
    private static bool version22NoticePending;
    private static long lastProcessedGameTick = long.MinValue;
    /// <summary>上次执行按秒逻辑的游戏秒；低帧率时一帧可能推进多刻，不能用 gameTick % 60 判断整秒。</summary>
    private static long lastProcessedSecond = long.MinValue;
    /// <summary>上次执行探索认领的 10 刻（六分之一秒）序号，与按秒逻辑同理按序号变化触发。</summary>
    private static long lastProcessedClaimSlot = long.MinValue;
    private static volatile bool popupPending;

    /// <summary>
    /// 完成数据加载后的运行缓存初始化。
    /// </summary>
    public static void Initialize() {
        GrowthTechnologyManager.SyncRuntimeEffects();
    }

    /// <summary>
    /// 在 Unity 主线程推进探索、同步成长效果并发送联机状态。
    /// </summary>
    public static void Tick() {
        if (!GameMain.isRunning || GameMain.mainPlayer == null) {
            return;
        }

        AdvancedRecipeCatalog.SyncUnlocks();
        if (NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsClient) { MonumentProjectiles.Flush(); }
        FlushPopups();
        long gameTick = GameMain.gameTick;
        if (gameTick == lastProcessedGameTick) {
            return;
        }
        lastProcessedGameTick = gameTick;

        // Update 与逻辑帧不同步：帧率低于 60 时两次 Update 之间 gameTick 可能跳过整秒刻，按序号变化判断。
        long second = gameTick / 60L;
        bool secondBoundary = second != lastProcessedSecond;
        lastProcessedSecond = second;
        long claimSlot = gameTick / 10L;
        if (claimSlot != lastProcessedClaimSlot) {
            lastProcessedClaimSlot = claimSlot;
            ExplorationManager.GameTick(gameTick, secondBoundary);
            RelicManager.CheckClaims();
        }
        if (secondBoundary) {
            RelicManager.Discover();
            ResearchManager.UpdateSacrificeBoosts(gameTick);
            SubspaceExpansion.GameTick(gameTick);
            MetadataExtraction.Refresh();
            AbilityTasks.Tick();
            MonumentManager.Tick();
            MonumentReceivers.Refresh();
        }
        ResearchManager.FlushMainThreadNotifications();
        FlushNotifications();

        if (secondBoundary) {
            GrowthTechnologyManager.SyncRuntimeEffects();
            TutorialManager.UpdateMilestoneTips();
            if (NebulaMultiplayerModAPI.IsMultiplayerActive && !NebulaMultiplayerModAPI.IsClient) {
                bool civilizationDirty = ResearchManager.TakeSnapshotDirty() | ExplorationManager.TakeSnapshotDirty()
                    | RelicManager.TakeDirty() | MetadataExtraction.TakeDirty() | MonumentManager.TakeDirty()
                    | MonumentReceivers.TakeDirty() | AbilityTasks.TakeDirty();
                bool dataCenterDirty = DataCenterInventory.TakeSnapshotDirty();
                bool stationModesDirty = StationModeSync.TakeDirty();
                NebulaMultiplayerModAPI.BroadcastAdvancedFractionatorState();
                NebulaMultiplayerModAPI.BroadcastCivilizationState(civilizationDirty, dataCenterDirty, stationModesDirty);
            }
        }
    }

    /// <summary>
    /// 将提示排入主线程队列。
    /// </summary>
    public static void QueueNotification(string text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return;
        }
        lock (NotificationSync) {
            var notifications = pendingNotifications ?? new Queue<string>();
            notifications.Enqueue(text);
            pendingNotifications = notifications;
        }
    }

    /// <summary>排队显示已结算的遗迹回收结果；关键信号依次弹窗确认，普通点只浮现提示。</summary>
    /// <param name="mark">已结算的点位副本，文字由本端按当前语言生成。</param>
    public static void QueueRecoveryPopup(ExplorationMark mark) {
        if (mark == null) { return; }
        if (!ExplorationManager.IsKeySignal(mark)) {
            QueueNotification(ExplorationManager.GetRecoveryText(mark));
            return;
        }
        MessageLog.Add(ExplorationManager.GetRecoveryText(mark));
        lock (NotificationSync) { PendingRecoveries.Enqueue(mark); popupPending = true; }
    }

    /// <summary>在成功载入2.2存档后，排队显示本次载入的游玩建议。</summary>
    public static void QueueVersion22Notice() {
        lock (NotificationSync) { version22NoticePending = true; popupPending = true; }
    }

    /// <summary>游戏界面就绪后逐条显示载入建议和回收结果，避免提示相互覆盖。</summary>
    private static void FlushPopups() {
        if (!popupPending || UIRoot.instance?.uiGame?.active != true || UIMessageBox.activeCount > 0) { return; }
        ExplorationMark recovery = null;
        bool showVersion22Notice;
        lock (NotificationSync) {
            showVersion22Notice = version22NoticePending;
            if (showVersion22Notice) {
                version22NoticePending = false;
            } else {
                if (PendingRecoveries.Count == 0) {
                    popupPending = false;
                    return;
                }
                recovery = PendingRecoveries.Dequeue();
            }
            popupPending = version22NoticePending || PendingRecoveries.Count > 0;
        }
        if (showVersion22Notice) {
            UIMessageBox.Show("FE.Save.Version22Notice.Title".Translate(), "FE.Save.Version22Notice.Body".Translate(),
                "确定".Translate(), UIMessageBox.INFO, null);
            return;
        }
        UIMessageBox.Show(ExplorationManager.GetSignalName(recovery), ExplorationManager.GetRecoveryText(recovery),
            "确定".Translate(), UIMessageBox.INFO, null);
    }

    /// <summary>
    /// 读取文明域状态。
    /// </summary>
    public static void Import(BinaryReader r) {
        bool loadedRelics = false;
        r.ReadBlocks(
            ("Research", ResearchManager.Import),
            ("Exploration", ExplorationManager.ImportLegacy),
            ("ExplorationState", ExplorationManager.Import),
            ("Relics", block => { loadedRelics = true; RelicManager.Import(block); }),
            ("Metadata", MetadataExtraction.ImportLegacy),
            ("MetadataState", MetadataExtraction.Import),
            ("Monument", MonumentManager.ImportLegacy),
            ("MonumentState", MonumentManager.Import),
            ("MonumentReceivers", MonumentReceivers.ImportLegacy),
            ("MonumentReceiversState", MonumentReceivers.Import),
            ("AbilityTasks", AbilityTasks.Import)
        );
        if (!loadedRelics) { RelicManager.IntoOtherSave(); }
    }

    /// <summary>
    /// 写入文明域状态。
    /// </summary>
    public static void Export(BinaryWriter w) {
        w.WriteBlocks(
            ("Research", ResearchManager.Export),
            ("ExplorationState", ExplorationManager.Export),
            ("Relics", RelicManager.Export),
            ("MetadataState", MetadataExtraction.Export),
            ("MonumentState", MonumentManager.Export),
            ("MonumentReceiversState", MonumentReceivers.Export),
            ("AbilityTasks", AbilityTasks.Export)
        );
    }

    /// <summary>
    /// 导入后恢复所有会影响运行的状态。
    /// </summary>
    public static void AfterImport() {
        AdvancedRecipeCatalog.SyncUnlocks(force: true);
        ResearchManager.RefreshAdvancedTowerInventoryMilestones();
        RelicManager.AfterImport();
        GrowthTechnologyManager.SyncRuntimeEffects();
        MonumentManager.Tick(refreshVanillaRecipes: false);
        if (!ExplorationManager.FirstRelicClaimed) {
            ExplorationManager.EnsureFirstRelicMark();
        }
    }

    /// <summary>
    /// 切档时清除全部文明域状态。
    /// </summary>
    public static void IntoOtherSave() {
        GrowthTechnologyManager.ResetRuntimeCache();
        ResearchManager.IntoOtherSave();
        ExplorationManager.IntoOtherSave();
        RelicManager.IntoOtherSave();
        CivilizationRecoveryManager.IntoOtherSave();
        MetadataExtraction.IntoOtherSave();
        MonumentManager.IntoOtherSave();
        MonumentReceivers.IntoOtherSave();
        AbilityTasks.Clear();
        MessageLog.Clear();
        lastProcessedGameTick = long.MinValue;
        lastProcessedSecond = long.MinValue;
        lastProcessedClaimSlot = long.MinValue;
        MemoryDeliverySync.ClearSessionState();
        MonumentProjectiles.Clear();
        StationModeSync.TakeDirty();
        lock (NotificationSync) {
            pendingNotifications = null;
            popupPending = false;
            PendingRecoveries.Clear();
            version22NoticePending = false;
        }
    }

    private static void FlushNotifications() {
        if (pendingNotifications == null || UIRoot.instance?.uiGame?.active != true) { return; }
        Queue<string> notifications;
        lock (NotificationSync) {
            notifications = pendingNotifications;
            pendingNotifications = null;
        }
        while (notifications != null && notifications.Count > 0) {
            UIRealtimeTip.Popup(notifications.Dequeue(), true, 2);
        }
    }
}
