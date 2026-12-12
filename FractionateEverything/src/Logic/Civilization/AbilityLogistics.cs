using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FE.Compatibility.Nebula;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

public static partial class AbilityTasks {
    private static readonly Dictionary<int, Dictionary<(int Planet, int Station), long>> UploadedByItem = [];
    private static readonly Dictionary<int, long> DownloadedMaterials = [];
    private static readonly List<(int Planet, int Station)> RemoveUploadSourcesBuffer = [];
    private static int downloadedActiveCount;

    private static void ClearLogisticsUnlocked() {
        UploadedByItem.Clear();
        DownloadedMaterials.Clear();
        Volatile.Write(ref downloadedActiveCount, 0);
    }

    private static void SetDownloadedUnlocked(int item, long value) {
        if (value <= 0) {
            DownloadedMaterials.Remove(item);
        } else {
            DownloadedMaterials[item] = value;
        }
        Volatile.Write(ref downloadedActiveCount, DownloadedMaterials.Count);
    }

    /// <summary>只统计实际入库、异站下载和随后投入生产的数量；来回搬运不会重复增加可用生产额度。</summary>
    internal static void RecordStationTransfer(int planet, int station, int item, int count, bool download) {
        if (count <= 0 || NebulaMultiplayerModAPI.IsClient || GrowthTechnologyManager.UltimateCapacity) { return; }
        lock (Sync) {
            if (!download) {
                var sourceKey = (planet, station);
                DownloadedMaterials.TryGetValue(item, out long pending);
                long returned = Math.Min(pending, count);
                if (returned > 0) {
                    SetDownloadedUnlocked(item, pending - returned);
                }
                long netUpload = count - returned;
                if (netUpload > 0) {
                    if (!UploadedByItem.TryGetValue(item, out var sources)) {
                        sources = [];
                        UploadedByItem[item] = sources;
                    }
                    sources.TryGetValue(sourceKey, out long previous);
                    long next = Math.Min(20000L, previous + netUpload);
                    if (next > 0) { sources[sourceKey] = next; }
                    Record("Upload", netUpload);
                }
            } else {
                int remaining = count;
                if (UploadedByItem.TryGetValue(item, out var sources) && sources.Count > 0) {
                    RemoveUploadSourcesBuffer.Clear();
                    foreach (var pair in sources) {
                        if (pair.Key.Planet == planet && pair.Key.Station == station) { continue; }
                        int moved = (int)Math.Min(remaining, pair.Value);
                        if (moved <= 0) { continue; }
                        remaining -= moved;
                        long left = pair.Value - moved;
                        if (left <= 0) { RemoveUploadSourcesBuffer.Add(pair.Key); }
                        else { sources[pair.Key] = left; }
                        if (remaining == 0) { break; }
                    }
                    if (RemoveUploadSourcesBuffer.Count > 0) {
                        for (int i = 0; i < RemoveUploadSourcesBuffer.Count; i++) {
                            sources.Remove(RemoveUploadSourcesBuffer[i]);
                        }
                        if (sources.Count == 0) { UploadedByItem.Remove(item); }
                    }
                }
                int downloaded = count - remaining;
                if (downloaded > 0) {
                    DownloadedMaterials.TryGetValue(item, out long previous);
                    SetDownloadedUnlocked(item, Math.Min(20000L, previous + downloaded));
                    Record("Download", downloaded);
                }
            }
        }
    }

    internal static void RecordMaterialUse(int item, int count) {
        if (count <= 0 || NebulaMultiplayerModAPI.IsClient || GrowthTechnologyManager.UltimateCapacity
            || Volatile.Read(ref downloadedActiveCount) == 0) { return; }
        lock (Sync) {
            if (!DownloadedMaterials.TryGetValue(item, out long pending) || pending <= 0) { return; }
            long used = Math.Min(pending, count);
            SetDownloadedUnlocked(item, pending - used);
            Record("LogisticsUse", used);
        }
    }

    private static void ExportUploadedMaterials(BinaryWriter writer) {
        List<(int Planet, int Station, int Item, long Count)> entries = [];
        foreach (var itemPair in UploadedByItem) {
            foreach (var sourcePair in itemPair.Value) {
                entries.Add((sourcePair.Key.Planet, sourcePair.Key.Station, itemPair.Key, sourcePair.Value));
            }
        }
        writer.WriteList(entries, (w, entry) => {
            w.Write(entry.Planet); w.Write(entry.Station); w.Write(entry.Item); w.Write(entry.Count);
        });
    }

    private static void ImportUploadedMaterials(BinaryReader reader) => reader.ReadList(r => {
        int planet = r.ReadInt32(), station = r.ReadInt32(), item = r.ReadInt32(); long count = r.ReadInt64();
        if (planet <= 0 || station <= 0 || item is <= 0 or >= 12000 || count is < 0 or > 20000) { throw new InvalidDataException("物流验证记录无效。"); }
        if (count <= 0) { return; }
        if (!UploadedByItem.TryGetValue(item, out var sources)) {
            sources = [];
            UploadedByItem[item] = sources;
        }
        sources[(planet, station)] = count;
    }, 1000000);

    private static void ExportDownloadedMaterials(BinaryWriter writer) => writer.WriteList(DownloadedMaterials, (w, pair) => {
        w.Write(pair.Key); w.Write(pair.Value);
    });

    private static void ImportDownloadedMaterials(BinaryReader reader) => reader.ReadList(r => {
        int item = r.ReadInt32(); long count = r.ReadInt64();
        if (item is <= 0 or >= 12000 || count is < 0 or > 20000) { throw new InvalidDataException("物流生产验证记录无效。"); }
        if (count > 0) {
            SetDownloadedUnlocked(item, count);
        }
    }, 12000);
}
