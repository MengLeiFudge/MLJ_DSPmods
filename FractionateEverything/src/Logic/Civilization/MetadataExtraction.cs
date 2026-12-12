using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using FE.Compatibility.Nebula;
using FE.Logic.DataCenter;
using FE.Logic.Items;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>只读原版生产峰值，自动将新增额度入库为实体；已有实体可在亚空间兑换能量碎片。</summary>
public static class MetadataExtraction {
    private static readonly Dictionary<int, long> Spent = [];
    private static readonly HashSet<string> Committed = [];
    private static readonly Dictionary<int, long> Peaks = [];
    private static ConfigEntry<double> crossWorldScale;
    private static double externalMultiplier = 1;
    private static bool dirty;
    /// <summary>峰值身份沿用原版元数据六种矩阵，不把新增食物矩阵误当成原版生产指标。</summary>
    public static readonly int[] MatrixIds = [I电磁矩阵, I能量矩阵, I结构矩阵, I信息矩阵, I引力矩阵, I宇宙矩阵];
    private static readonly long[] LastProductionPeaks = new long[MatrixIds.Length];
    private static readonly long[] ProductionPeaks = new long[MatrixIds.Length];
    private static bool productionNeedsSettlement = true;
    private static long currentSeedKey;
    private static List<ClusterPropertyData> cachedPropertyDatas;
    private static double otherWorldProduction;

    /// <summary>跨星图宇宙矩阵峰值的线性尺度；只影响已建成丰碑的额外加速。</summary>
    public static void Bind(ConfigFile config) => crossWorldScale = config.Bind("Monument", "CrossWorldMetadataScale", 1000000d,
        new ConfigDescription("Other star charts' universe-matrix production peak per additional monument multiplier.",
            new AcceptableValueRange<double>(1d, 1e15d)));

    /// <summary>声明由领域事务提供的真实来源，不虚构普通制造配方。</summary>
    public static void RegisterSources() {
        ItemAvailability.RegisterExternalSource(I能量碎片);
        ItemAvailability.RegisterExternalSource(IFE实体元数据);
    }

    /// <summary>以亚空间库存锁作为事务锁，导出、扣账及入库具有同一提交边界。</summary>
    public static long Available(int matrixId) {
        lock (DataCenterInventory.centerItemCount) {
            return Math.Max(0, Read(Peaks, matrixId) - Read(Spent, matrixId));
        }
    }

    /// <summary>当前存档各矩阵的峰值与累计已结算额度，供丰碑页只读展示。</summary>
    public static (int MatrixId, long Peak, long Extracted)[] Snapshot() {
        lock (DataCenterInventory.centerItemCount) {
            return MatrixIds.Select(id => (id, Read(Peaks, id), Read(Spent, id))).ToArray();
        }
    }

    public static double ExternalMultiplier {
        get { lock (DataCenterInventory.centerItemCount) { return externalMultiplier; } }
    }

    /// <summary>按秒读取当前指标；不调用会为缺失条目插入零值的原版查询方法。</summary>
    public static void Refresh() {
        if (NebulaMultiplayerModAPI.IsClient) { return; }
        long[] peaks = ProductionPeaks;
        Array.Clear(peaks, 0, peaks.Length);
        List<IDCNT> production = GameMain.history?.propertyData?.totalProduction;
        for (int i = 0; production != null && i < production.Count; i++) {
            IDCNT entry = production[i];
            int index = Array.IndexOf(MatrixIds, entry.id);
            if (index >= 0 && entry.count > peaks[index]) { peaks[index] = entry.count; }
        }
        double multiplier = GetExternalMultiplier();
        bool changed = productionNeedsSettlement || externalMultiplier != multiplier;
        for (int i = 0; !changed && i < peaks.Length; i++) { changed = peaks[i] != LastProductionPeaks[i]; }
        if (!changed) { return; }

        long accepted = 0, newCount = 0;
        lock (DataCenterInventory.centerItemCount) {
            productionNeedsSettlement = false;
            for (int i = 0; i < MatrixIds.Length; i++) {
                int matrix = MatrixIds[i];
                long peak = peaks[i];
                LastProductionPeaks[i] = peak;
                if (Read(Peaks, matrix) != peak) { Peaks[matrix] = peak; dirty = true; }
                long spent = Read(Spent, matrix);
                long pending = Math.Max(0, peak - spent);
                if (pending == 0) { continue; }
                // 仅扣除实际入库量，未接收的额度留待下次结算。
                long stored = DataCenterInventory.AddStoredItem(IFE实体元数据, pending, 0,
                    StorageSource.Manual, out newCount).Stored;
                productionNeedsSettlement |= stored < pending;
                if (stored == 0) { continue; }
                Spent[matrix] = checked(spent + stored);
                accepted += stored;
                dirty = true;
            }
            if (externalMultiplier != multiplier) { externalMultiplier = multiplier; dirty = true; }
        }
        if (accepted > 0) { DataCenterInventory.NotifyItemAdded(IFE实体元数据, accepted, 0, newCount, false); }
    }

    private static double GetExternalMultiplier() {
        long seedKey = GameMain.data?.gameDesc?.seedKey64 ?? 0;
        var propertyDatas = DSPGame.propertySystem?.propertyDatas;
        if (seedKey != currentSeedKey || !ReferenceEquals(propertyDatas, cachedPropertyDatas)) {
            currentSeedKey = seedKey;
            cachedPropertyDatas = propertyDatas;
            // 当前星图之外的历史记录只在进入世界时汇总，同一星图取峰值。
            var peaksBySeed = new Dictionary<long, long>();
            if (propertyDatas != null) {
                foreach (var cluster in propertyDatas) {
                    if (cluster == null || cluster.seedKey == seedKey || cluster.totalProduction == null) { continue; }
                    foreach (IDCNT entry in cluster.totalProduction) {
                        if (entry.id != I宇宙矩阵 || entry.count <= 0) { continue; }
                        if (!peaksBySeed.TryGetValue(cluster.seedKey, out long peak) || entry.count > peak) {
                            peaksBySeed[cluster.seedKey] = entry.count;
                        }
                    }
                }
            }
            otherWorldProduction = 0d;
            foreach (long peak in peaksBySeed.Values) { otherWorldProduction += peak; }
        }
        double scale = crossWorldScale?.Value ?? 1000000d;
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0) { scale = 1000000d; }
        return 1 + otherWorldProduction / scale;
    }

    /// <summary>将亚空间已有元数据按1:1兑换能量碎片；主机在同一库存锁内提交，重复流水不发货。</summary>
    internal static int Exchange(string requestId, int requested) {
        if (NebulaMultiplayerModAPI.IsClient || !Guid.TryParseExact(requestId, "N", out _)
            || requested is < 1 or > 100) { return 0; }
        int output = I能量碎片;
        long accepted;
        long newCount;
        lock (DataCenterInventory.centerItemCount) {
            if (!Committed.Add(requestId)) { return 0; }
            int count = (int)Math.Min(requested, DataCenterInventory.GetModDataItemCount(IFE实体元数据));
            if (count <= 0 || !LDB.items.Exist(output)) { return 0; }
            // 指定来源是亚空间内已有实体。先确定实际可入库量，再在同一锁内扣除等量元数据。
            accepted = DataCenterInventory.AddStoredItem(output, count, 0, StorageSource.Manual, out newCount).Stored;
            if (accepted > 0) {
                DataCenterInventory.TakeItemFromModData(IFE实体元数据, (int)accepted, out _);
                dirty = true;
            }
        }
        if (accepted > 0) { DataCenterInventory.NotifyItemAdded(output, accepted, 0, newCount, false); }
        return (int)accepted;
    }

    private static long Read(Dictionary<int, long> values, int id) => values.TryGetValue(id, out long value) ? value : 0;

    public static bool TakeDirty() {
        lock (DataCenterInventory.centerItemCount) { bool result = dirty; dirty = false; return result; }
    }

    public static void Export(BinaryWriter writer) {
        lock (DataCenterInventory.centerItemCount) {
            writer.WriteBlocks(
                ("Spent", w => w.WriteList(Spent, (item, pair) => { item.Write(pair.Key); item.Write(pair.Value); })),
                ("Peaks", w => w.WriteList(Peaks, (item, pair) => { item.Write(pair.Key); item.Write(pair.Value); })),
                ("ExternalMultiplier", w => w.Write(externalMultiplier)),
                ("Committed", w => w.WriteList(Committed, (item, id) => item.Write(id)))
            );
        }
    }

    /// <summary>分别恢复额度、峰值、倍率与流水，删除其中一项不影响其余状态。</summary>
    public static void Import(BinaryReader reader) {
        lock (DataCenterInventory.centerItemCount) {
            IntoOtherSave();
            reader.ReadBlocks(
                ("Spent", r => ReadAmounts(r, Spent)),
                ("Peaks", r => ReadAmounts(r, Peaks)),
                ("ExternalMultiplier", r => {
                    double value = r.ReadDouble();
                    if (double.IsNaN(value) || double.IsInfinity(value) || value < 1d) {
                        throw new InvalidDataException("跨档元数据倍率无效。");
                    }
                    externalMultiplier = value;
                }),
                ("Committed", r => r.ReadList(item => {
                    string id = item.ReadString();
                    if (!Guid.TryParseExact(id, "N", out _) || !Committed.Add(id)) {
                        throw new InvalidDataException("FE元数据流水无效。");
                    }
                }))
            );
        }
    }

    /// <summary>按物品身份恢复单项额度，已移除的矩阵不会中断后续记录。</summary>
    private static void ReadAmounts(BinaryReader reader, Dictionary<int, long> target) {
        reader.ReadList(item => {
            int id = item.ReadInt32();
            long value = item.ReadInt64();
            if (value < 0 || target.ContainsKey(id)) { throw new InvalidDataException("FE元数据额度无效。"); }
            if (MatrixIds.Contains(id)) { target.Add(id, value); }
        }, 12000);
    }

    /// <summary>读取已有的顺序布局元数据块。</summary>
    public static void ImportLegacy(BinaryReader reader) {
        lock (DataCenterInventory.centerItemCount) {
            if (reader.ReadInt32() != 1) { throw new InvalidDataException("不支持的FE元数据格式。"); }
            Spent.Clear(); Peaks.Clear(); Committed.Clear();
            productionNeedsSettlement = true;
            int count = reader.ReadInt32();
            if (count is < 0 or > 6) { throw new InvalidDataException("FE元数据种类数无效。"); }
            for (int i = 0; i < count; i++) {
                int id = reader.ReadInt32(); long spent = reader.ReadInt64(); long peak = reader.ReadInt64();
                if (!MatrixIds.Contains(id) || spent < 0 || peak < 0 || Spent.ContainsKey(id)) { throw new InvalidDataException("FE元数据额度无效。"); }
                Spent.Add(id, spent); Peaks.Add(id, peak);
            }
            externalMultiplier = reader.ReadDouble();
            if (double.IsNaN(externalMultiplier) || double.IsInfinity(externalMultiplier) || externalMultiplier < 1) { throw new InvalidDataException("跨档元数据倍率无效。"); }
            int requests = reader.ReadInt32();
            if (requests < 0 || requests > 1000000) { throw new InvalidDataException("FE元数据流水数无效。"); }
            for (int i = 0; i < requests; i++) {
                string request = reader.ReadString();
                if (!Guid.TryParseExact(request, "N", out _) || !Committed.Add(request)) { throw new InvalidDataException("FE元数据流水无效。"); }
            }
            dirty = false;
        }
    }

    public static void IntoOtherSave() {
        lock (DataCenterInventory.centerItemCount) {
            Spent.Clear(); Peaks.Clear(); Committed.Clear(); externalMultiplier = 1; dirty = false;
            productionNeedsSettlement = true;
            cachedPropertyDatas = null;
            otherWorldProduction = 0d;
        }
    }
}
