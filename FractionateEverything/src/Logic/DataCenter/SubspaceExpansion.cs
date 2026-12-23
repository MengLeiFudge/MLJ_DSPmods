using System;
using System.IO;
using System.Threading;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using FE.Logic.Items;
using static FE.Utils.Utils;

namespace FE.Logic.DataCenter;

/// <summary>管理矩阵供料与永久仓储倍率；全部解析塔共享一份供料缓存和每秒结算额度。</summary>
public static class SubspaceExpansion {
    /// <summary>每档最多预存一分钟供料，避免多塔或大堆叠无限预支扩容。</summary>
    private const int SupplyLimit = 60;
    /// <summary>有限仓储的数值保护上限，终极仓储另走库存的无限容量边界。</summary>
    private const double MaximumScale = 1000000d;
    /// <summary>开放终极仓储任务的永久容量倍率。</summary>
    public const double UltimateRequiredScale = 35d;
    private static readonly object Sync = new();
    /// <summary>蓝至白六档尚未结算的供料秒数，每件矩阵对应一秒。</summary>
    private static readonly int[] Supplies = new int[6];
    /// <summary>各档独立积累的倍率增量；不含初始倍率1。</summary>
    private static readonly double[] Gains = new double[6];
    /// <summary>自动入库超额物料的不可逆价值累计；每分钟折算一次永久扩容。</summary>
    private static double overflowValue;
    private static double overflowGain;
    private static double cachedBaseScale = 1d;
    private static long lastSecond = long.MinValue;
    private static bool snapshotDirty;

    /// <summary>当前永久容量倍率，含已收集遗物的倍率；库存热路径无锁读取。</summary>
    public static double CapacityScale => Math.Min(MaximumScale,
        Volatile.Read(ref cachedBaseScale) * RelicBonuses.SubspaceCapacityMultiplier);

    private static double GetBaseScaleUnsafe() {
        double scale = 1d + overflowGain;
        foreach (double gain in Gains) { scale += gain; }
        return scale;
    }

    internal static bool CanExpand => !GrowthTechnologyManager.UltimateCapacity && CapacityScale < MaximumScale;

    private static void PublishScaleUnsafe() {
        bool previous = CanExpand;
        Volatile.Write(ref cachedBaseScale, GetBaseScaleUnsafe());
        if (previous != CanExpand) { FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged(); }
    }

    /// <summary>仅登记已从自动来源扣除的超额物料价值；不生成任何可提取实体。</summary>
    internal static void AddOverflowValue(double value) {
        if (value <= 0d || double.IsNaN(value) || double.IsInfinity(value)) { return; }
        lock (Sync) {
            AccumulateOverflowUnsafe(value);
        }
    }

    /// <summary>主机收到探索扩容脉冲时立即累加溢出价值并发布容量倍率。</summary>
    public static void AddOverflowPulse(double value) {
        if (NebulaMultiplayerModAPI.IsClient || value <= 0d || double.IsNaN(value) || double.IsInfinity(value)) { return; }
        lock (Sync) {
            if (GrowthTechnologyManager.UltimateCapacity) { return; }
            AccumulateOverflowUnsafe(value);
            RefreshOverflowGainUnsafe();
            PublishScaleUnsafe();
        }
    }

    private static void AccumulateOverflowUnsafe(double value) {
        overflowValue = Math.Min(double.MaxValue - value, overflowValue) + value;
        snapshotDirty = true;
    }

    private static void RefreshOverflowGainUnsafe() {
        double gain = Math.Min(MaximumScale - 1d, Math.Sqrt(1d + overflowValue / 100000000d) - 1d);
        snapshotDirty |= gain != overflowGain;
        overflowGain = gain;
    }

    /// <summary>是否已达到终极仓储任务要求的累计容量。</summary>
    public static bool UltimateQuestReady => CapacityScale >= UltimateRequiredScale;

    /// <summary>查询当前档矩阵是否还有扩容供料空间；客户端读取同步状态，不执行收料。</summary>
    /// <param name="itemId">矩阵物品身份。</param>
    /// <returns>通信已恢复、仍可扩容且当前档缓存有空位时为true。</returns>
    public static bool CanSupplyMatrix(int itemId) {
        int stage = GetAcceptingMatrixStage(itemId);
        if (stage < 0) { return false; }
        lock (Sync) { return GetSupplyRoomUnsafe(stage) > 0; }
    }

    /// <summary>收取本批矩阵作为全局扩容供料；多余输入由解析塔保留增产点回流。</summary>
    /// <param name="itemId">六种主线矩阵之一。</param>
    /// <param name="count">输入件数。</param>
    /// <returns>本次实际消费并转入供料缓存的件数。</returns>
    public static int SupplyMatrix(int itemId, int count) {
        if (count <= 0 || NebulaMultiplayerModAPI.IsClient) { return 0; }
        int stage = GetAcceptingMatrixStage(itemId);
        if (stage < 0) { return 0; }
        lock (Sync) {
            int accepted = Math.Min(count, GetSupplyRoomUnsafe(stage));
            if (accepted <= 0) { return 0; }
            Supplies[stage] += accepted;
            snapshotDirty = true;
            return accepted;
        }
    }

    /// <summary>在扩容锁外检查物品和玩法资格，避免通信查询反向取得探索锁。</summary>
    /// <param name="itemId">输入物品身份。</param>
    /// <returns>可接收的矩阵档位；身份无效、通信未恢复或终极仓储已完成时为-1。</returns>
    private static int GetAcceptingMatrixStage(int itemId) {
        int stage = Array.IndexOf(ItemManager.MainProgressMatrixIds, itemId);
        return stage >= 0 && CivilizationRecoveryManager.HasDataCenterCommunication
               && !GrowthTechnologyManager.UltimateCapacity ? stage : -1;
    }

    /// <summary>在持有扩容锁时读取本档可收取件数；达到倍率上限后停止收料。</summary>
    /// <param name="stage">已经通过资格检查的矩阵档位，范围0～5。</param>
    /// <returns>本档剩余供料空间。</returns>
    private static int GetSupplyRoomUnsafe(int stage) =>
        CapacityScale >= MaximumScale ? 0 : SupplyLimit - Supplies[stage];

    /// <summary>每秒并行消费各档供料，各自积分；每分钟更新溢出贡献，不补算离线时间。</summary>
    /// <param name="gameTick">60刻每秒的原版游戏时钟。</param>
    public static void GameTick(long gameTick) {
        if (NebulaMultiplayerModAPI.IsClient || GrowthTechnologyManager.UltimateCapacity) { return; }
        long second = gameTick / 60L;
        lock (Sync) {
            if (second <= lastSecond) { return; }
            bool minuteChanged = lastSecond == long.MinValue || second / 60L != lastSecond / 60L;
            lastSecond = second;
            if (minuteChanged) {
                RefreshOverflowGainUnsafe();
                PublishScaleUnsafe();
            }
            if (CapacityScale >= MaximumScale) { return; }
            for (int stage = 0; stage < Supplies.Length; stage++) {
                if (Supplies[stage] <= 0) { continue; }
                Supplies[stage]--;
                // 每档沿用原积分曲线，S_i从0起算，总倍率为1+各档增量之和。
                double shifted = Gains[stage] + 11d;
                Gains[stage] = Math.Min(MaximumScale - 1d,
                    Math.Sqrt(shifted * shifted + (1 << stage) / 30d) - 11d);
                snapshotDirty = true;
            }
            PublishScaleUnsafe();
        }
    }

    /// <summary>供界面读取所有正在生效的矩阵位，不公开增长数值。</summary>
    public static int GetActiveMatrixMask() {
        lock (Sync) {
            if (GrowthTechnologyManager.UltimateCapacity || CapacityScale >= MaximumScale) { return 0; }
            int mask = 0;
            for (int stage = 0; stage < Supplies.Length; stage++) {
                if (Supplies[stage] > 0) { mask |= 1 << stage; }
            }
            return mask;
        }
    }

    /// <summary>按蓝至白矩阵顺序取得供料缓存和各档倍率增量。</summary>
    public static (int MatrixId, int SupplySeconds, double Gain)[] GetTierSnapshots() {
        lock (Sync) {
            var tiers = new (int MatrixId, int SupplySeconds, double Gain)[Supplies.Length];
            for (int i = 0; i < tiers.Length; i++) {
                tiers[i] = (ItemManager.MainProgressMatrixIds[i], Supplies[i], Gains[i]);
            }
            return tiers;
        }
    }

    /// <summary>已经折算并计入有限仓储倍率的永久溢出增量。</summary>
    public static double OverflowGain {
        get { lock (Sync) { return overflowGain; } }
    }

    /// <summary>由库存快照调度统一取走并清除扩容状态的待同步标记。</summary>
    /// <returns>供料或倍率是否发生了变化。</returns>
    public static bool TakeSnapshotDirty() {
        lock (Sync) { bool dirty = snapshotDirty; snapshotDirty = false; return dirty; }
    }

    /// <summary>写入DataCenter的ExpansionState子块，存档和联机快照共用。</summary>
    /// <param name="writer">子块输出流。</param>
    public static void Export(BinaryWriter writer) {
        lock (Sync) {
            writer.WriteBlocks(
                ("Gains", w => w.WriteList(ItemManager.MainProgressMatrixIds, (item, id) => { item.Write(id); item.Write(Gains[Array.IndexOf(ItemManager.MainProgressMatrixIds, id)]); })),
                ("OverflowValue", w => w.Write(overflowValue)),
                ("OverflowGain", w => w.Write(overflowGain)),
                ("LastSecond", w => w.Write(lastSecond)),
                ("Supplies", w => w.WriteList(ItemManager.MainProgressMatrixIds, (item, id) => { item.Write(id); item.Write(Supplies[Array.IndexOf(ItemManager.MainProgressMatrixIds, id)]); }))
            );
        }
    }

    /// <summary>独立恢复扩容字段；按存档数量消费数组条目，以稳定矩阵身份定位，未知身份跳过。</summary>
    public static void Import(BinaryReader reader) {
        IntoOtherSave();
        lock (Sync) {
            reader.ReadBlocks(
                ("Gains", r => {
                    r.ReadList(item => {
                        int index = Array.IndexOf(ItemManager.MainProgressMatrixIds, item.ReadInt32());
                        double value = ReadFinite(item, 0d, MaximumScale);
                        if (index >= 0 && index < Gains.Length) { Gains[index] = value; }
                    }, 12000);
                }),
                ("OverflowValue", r => overflowValue = ReadFinite(r, 0d, double.MaxValue)),
                ("OverflowGain", r => overflowGain = ReadFinite(r, 0d, MaximumScale)),
                ("LastSecond", r => {
                    long second = r.ReadInt64();
                    if (second < 0 && second != long.MinValue || second > long.MaxValue / 60L) {
                        throw new InvalidDataException("亚空间扩容时钟无效。");
                    }
                    lastSecond = second;
                }),
                ("Supplies", r => {
                    r.ReadList(item => {
                        int index = Array.IndexOf(ItemManager.MainProgressMatrixIds, item.ReadInt32());
                        int supply = item.ReadInt32();
                        if (supply < 0 || supply > SupplyLimit) { throw new InvalidDataException("亚空间扩容供料无效。"); }
                        if (index >= 0 && index < Supplies.Length) { Supplies[index] = supply; }
                    }, 12000);
                })
            );
            PublishScaleUnsafe();
        }
    }

    /// <summary>读取已有的顺序布局扩容块，写入统一使用独立字段块。</summary>
    /// <param name="reader">旧Expansion块的输入流。</param>
    public static void ImportLegacy(BinaryReader reader) {
        int version = reader.ReadInt32();
        if (version != 2) { throw new InvalidDataException("亚空间扩容版本无效。"); }
        double[] gains = new double[Gains.Length];
        for (int i = 0; i < gains.Length; i++) { gains[i] = ReadFinite(reader, 0d, MaximumScale); }
        double value = ReadFinite(reader, 0d, double.MaxValue);
        double converted = ReadFinite(reader, 0d, MaximumScale);
        long second = reader.ReadInt64();
        if (second < 0 && second != long.MinValue || second > long.MaxValue / 60L) {
            throw new InvalidDataException("亚空间扩容时钟无效。");
        }
        int[] supplies = new int[Supplies.Length];
        for (int i = 0; i < supplies.Length; i++) {
            supplies[i] = reader.ReadInt32();
            if (supplies[i] < 0 || supplies[i] > SupplyLimit) { throw new InvalidDataException("亚空间扩容供料无效。"); }
        }
        lock (Sync) {
            Array.Copy(gains, Gains, gains.Length);
            overflowValue = value;
            overflowGain = converted;
            lastSecond = second;
            Array.Copy(supplies, Supplies, supplies.Length);
            snapshotDirty = false;
            PublishScaleUnsafe();
        }
    }

    /// <summary>切档恢复初始容量并清空供料、结算时钟和待同步标记。</summary>
    public static void IntoOtherSave() {
        lock (Sync) {
            Array.Clear(Gains, 0, Gains.Length);
            overflowValue = 0d;
            overflowGain = 0d;
            lastSecond = long.MinValue;
            Array.Clear(Supplies, 0, Supplies.Length);
            snapshotDirty = false;
            PublishScaleUnsafe();
        }
    }

    /// <summary>持久化边界拒绝非有限或越界数值。</summary>
    private static double ReadFinite(BinaryReader reader, double minimum, double maximum) {
        double value = reader.ReadDouble();
        if (double.IsNaN(value) || double.IsInfinity(value) || value < minimum || value > maximum) {
            throw new InvalidDataException("亚空间扩容数值无效。");
        }
        return value;
    }
}
