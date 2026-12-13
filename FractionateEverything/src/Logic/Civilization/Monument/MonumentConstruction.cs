using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization.Relics;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Monument;

internal static partial class MonumentManager {
    private sealed class ShellRecord {
        internal int Quota;
        internal long TotalCount;
        internal readonly Dictionary<int, int> Counts = [];
    }

    private static readonly HashSet<int> MonumentStars = [];
    private static readonly Dictionary<(int Star, int Layer, int Kind, int Id), int> Structures = [];
    private static readonly Dictionary<(int Star, int Layer, int Id), ShellRecord> Shells = [];
    private static readonly Dictionary<(int Star, int Matrix), (long Tick, bool Available)> SailAvailability = [];
    private static readonly Dictionary<int, long> RefreshStructuresBuffer = [];
    private static readonly Dictionary<int, Dictionary<int, long>> RefreshSailsBuffer = [];
    private static readonly List<(int Star, int Layer, int Kind, int Id)> RemoveStructureKeysBuffer = [];
    private static readonly List<(int Star, int Layer, int Id)> RemoveShellKeysBuffer = [];
    private static readonly HashSet<int> EmptyIntSet = [];
    private static volatile bool hasMonumentStars;
    private static volatile bool hasConstructionStars;
    private static volatile int shellRecordCount;
    private static volatile HashSet<int> monumentStarsSnapshot = EmptyIntSet;
    private static volatile HashSet<int> constructionStarsSnapshot = EmptyIntSet;
    private static volatile HashSet<int> shellStarsSnapshot = EmptyIntSet;
    [ThreadStatic] private static bool constructingSail;

    /// <summary>在持 Sync 锁修改集合后发布不可变只读快照，供多线程工厂与戴森球热路径无锁 O(1) 查询。</summary>
    private static void PublishSnapshotsUnlocked() {
        if (MonumentStars.Count == 0) {
            monumentStarsSnapshot = EmptyIntSet;
            hasMonumentStars = false;
        } else {
            monumentStarsSnapshot = new HashSet<int>(MonumentStars);
            hasMonumentStars = true;
        }

        if (Structures.Count == 0) {
            constructionStarsSnapshot = EmptyIntSet;
            hasConstructionStars = false;
        } else {
            HashSet<int> stars = [];
            foreach (var key in Structures.Keys) { stars.Add(key.Star); }
            constructionStarsSnapshot = stars;
            hasConstructionStars = true;
        }

        if (Shells.Count == 0) {
            shellStarsSnapshot = EmptyIntSet;
            shellRecordCount = 0;
        } else {
            HashSet<int> stars = [];
            foreach (var key in Shells.Keys) { stars.Add(key.Star); }
            shellStarsSnapshot = stars;
            shellRecordCount = Shells.Count;
        }
    }

    private static DysonSphere Sphere(int star) {
        var spheres = GameMain.data?.dysonSpheres;
        return spheres != null && star > 0 && star <= spheres.Length ? spheres[star - 1] : null;
    }

    /// <summary>主机校验并切换星系的“分馏丰碑”巨构身份；与普通戴森球及其他巨构互斥。</summary>
    internal static bool TrySetMonumentStar(int starId, bool enabled, out string errorKey) {
        errorKey = "";
        if (NebulaMultiplayerModAPI.IsClient) { return false; }
        StarData star = GameMain.galaxy?.StarById(starId);
        if (star == null) { return false; }
        bool sandbox = GameMain.data?.gameDesc?.isSandboxMode == true;
        DysonSphere sphere = Sphere(starId);
        lock (Sync) {
            if (MonumentStars.Contains(starId) == enabled) { return true; }
            if (enabled && !IsMonumentUnlocked) {
                errorKey = "FE.Monument.StageLocked";
                return false;
            }
            bool hasExistingParts = (sphere != null && sphere.totalNodeCount > 0)
                || (!enabled && (Structures.Keys.Any(k => k.Star == starId) || Shells.Keys.Any(k => k.Star == starId)));
            if (!sandbox && hasExistingParts) {
                errorKey = "FE.Monument.ClearSphereFirst";
                return false;
            }
            if (enabled) {
                MoreMegaStructure.ClearOtherMegaTypeForMonument(starId);
                MonumentStars.Add(starId);
            } else {
                MonumentStars.Remove(starId);
            }
            foreach (var key in SailAvailability.Keys.Where(k => k.Star == starId).ToArray()) {
                SailAvailability.Remove(key);
            }
            PublishSnapshotsUnlocked();
            dirty = true;
        }
        MonumentReceivers.SyncStarReceivers(starId);
        return true;
    }

    /// <summary>客户端接收主机确认的星系丰碑规划结果。</summary>
    internal static void ApplyMonumentStarFromHost(int starId, bool enabled) {
        if (starId <= 0) { return; }
        lock (Sync) {
            if (enabled) { MonumentStars.Add(starId); }
            else { MonumentStars.Remove(starId); }
            foreach (var key in SailAvailability.Keys.Where(k => k.Star == starId).ToArray()) {
                SailAvailability.Remove(key);
            }
            PublishSnapshotsUnlocked();
        }
        if (enabled) { MoreMegaStructure.ClearOtherMegaTypeForMonument(starId); }
        MonumentReceivers.SyncStarReceivers(starId);
    }

    /// <summary>其他巨构模组将星系切换为非戴森球巨构时清除 FE 丰碑标记，保持星系互斥。</summary>
    internal static void ClearMonumentStarFromExternal(int starId) {
        if (starId <= 0) { return; }
        bool changed;
        lock (Sync) {
            changed = MonumentStars.Remove(starId);
            if (changed) {
                foreach (var key in SailAvailability.Keys.Where(k => k.Star == starId).ToArray()) {
                    SailAvailability.Remove(key);
                }
                PublishSnapshotsUnlocked();
                dirty = true;
            }
        }
        if (changed) { MonumentReceivers.SyncStarReceivers(starId); }
    }

    internal static void RecordStructure(int star, object part) {
        if (NebulaMultiplayerModAPI.IsClient || !IsMonumentStar(star)) { return; }
        var key = part switch {
            DysonNode node => (star, node.layerId, 0, node.id),
            DysonFrame frame => (star, frame.layerId, 1, frame.id),
            _ => default,
        };
        if (key.Item4 <= 0) { return; }
        lock (Sync) {
            bool hadStar = constructionStarsSnapshot.Contains(star);
            Structures.TryGetValue(key, out int previous);
            Structures[key] = checked(previous + 1);
            if (!hadStar) { PublishSnapshotsUnlocked(); }
            dirty = true;
        }
    }

    /// <summary>每片专属帆只建一个真实细胞；首次进入球壳时按剩余空间为各类等额留位。</summary>
    internal static bool ReceiveSail(int star, int matrix) {
        if (NebulaMultiplayerModAPI.IsClient || !IsMonumentStar(star) || Array.BinarySearch(matrixIds, matrix) < 0) { return false; }
        DysonSphere sphere = Sphere(star);
        if (sphere == null) { return false; }
        lock (sphere.dysonSphere_mx) {
            lock (Sync) {
                foreach (DysonSphereLayer layer in sphere.layersIdBased) {
                    if (layer == null) { continue; }
                    for (int id = 1; id < layer.shellCursor; id++) {
                        DysonShell shell = layer.shellPool[id];
                        if (shell == null || shell.id != id || shell.cellPoint >= shell.cellPointMax) { continue; }
                        var key = (star, layer.id, id);
                        Shells.TryGetValue(key, out ShellRecord record);
                        int quota;
                        if (record != null) {
                            quota = record.Quota;
                        } else {
                            int pending = 0;
                            foreach (int nodeId in shell.nodeIndexMap.Keys) {
                                DysonNode pendingNode = layer.nodePool[nodeId];
                                if (pendingNode != null) { pending += pendingNode.cpOrdered; }
                            }
                            quota = Math.Max(0, shell.cellPointMax - shell.cellPoint - pending) / matrixIds.Length;
                        }
                        int count = record != null && record.Counts.TryGetValue(matrix, out int current) ? current : 0;
                        if (count >= quota) { continue; }
                        foreach (var pair in shell.nodeIndexMap) {
                            DysonNode node = layer.nodePool[pair.Key];
                            int index = pair.Value;
                            if (node == null || node.sp < node.spMax || node.cpReqOrder <= 0
                                || shell.nodecps[index] >= (shell.vertsqOffset[index + 1] - shell.vertsqOffset[index]) * shell.cpPerVertex) { continue; }
                            constructingSail = true;
                            try { if (!shell.Construct(index)) { continue; } }
                            finally { constructingSail = false; }
                            bool addedShell = record == null;
                            if (addedShell) { Shells.Add(key, record = new ShellRecord { Quota = quota }); }
                            record.Counts[matrix] = count + 1;
                            record.TotalCount++;
                            if (addedShell) { PublishSnapshotsUnlocked(); }
                            node.RecalcCpReq();
                            MonumentProjectiles.SendCell(star, layer.id, id, index, shell.nodecps[index]);
                            sphere.needRecalculatePower = true;
                            dirty = true;
                            return true;
                        }
                    }
                }
                return false;
            }
        }
    }

    /// <summary>配额满时弹射器暂停；已发射但未能吸附的帆不冒领建造成果。</summary>
    internal static bool CanReceiveSail(int star, int matrix) {
        lock (Sync) {
            var key = (star, matrix);
            if (SailAvailability.TryGetValue(key, out var cached) && cached.Tick == GameMain.gameTick / 60) { return cached.Available; }
            bool available = FindSailSpace(star, matrix);
            SailAvailability[key] = (GameMain.gameTick / 60, available);
            return available;
        }
    }

    private static bool FindSailSpace(int star, int matrix) {
        DysonSphere sphere = Sphere(star);
        if (sphere == null || matrixIds.Length == 0 || !MonumentStars.Contains(star)) { return false; }
        lock (Sync) {
            foreach (DysonSphereLayer layer in sphere.layersIdBased) {
                if (layer == null) { continue; }
                for (int id = 1; id < layer.shellCursor; id++) {
                    DysonShell shell = layer.shellPool[id];
                    if (shell == null || shell.id != id) { continue; }
                    bool hasOpenNode = false;
                    foreach (var pair in shell.nodeIndexMap) {
                        DysonNode node = layer.nodePool[pair.Key];
                        if (node != null && node.sp >= node.spMax && node.cpReqOrder > 0
                            && shell.nodecps[pair.Value] < (shell.vertsqOffset[pair.Value + 1] - shell.vertsqOffset[pair.Value]) * shell.cpPerVertex) {
                            hasOpenNode = true;
                            break;
                        }
                    }
                    if (!hasOpenNode) { continue; }
                    if (!Shells.TryGetValue((star, layer.id, id), out ShellRecord record)) {
                        if (shell.cellPointMax - shell.cellPoint >= matrixIds.Length) { return true; }
                    } else if ((!record.Counts.TryGetValue(matrix, out int count) || count < record.Quota)
                               && shell.cellPoint < shell.cellPointMax) { return true; }
                }
            }
            return false;
        }
    }

    private static bool OrdinaryCellAllowed(DysonShell shell) {
        if (shellRecordCount == 0) { return true; }
        int starId = shell.dysonSphere.starData.id;
        if (!shellStarsSnapshot.Contains(starId)) { return true; }
        lock (Sync) {
            if (!Shells.TryGetValue((starId, shell.layerId, shell.id), out ShellRecord record)) { return true; }
            long reserved = (long)record.Quota * matrixIds.Length - record.TotalCount;
            return shell.cellPointMax - shell.cellPoint > reserved;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DysonShell), nameof(DysonShell.Construct))]
    private static bool DysonShell_Construct_Prefix(DysonShell __instance, ref bool __result) {
        if (constructingSail || OrdinaryCellAllowed(__instance)) { return true; }
        __result = false; return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DysonNode), nameof(DysonNode.OrderConstructCp))]
    private static bool DysonNode_OrderConstructCp_Prefix(DysonNode __instance) {
        if (shellRecordCount == 0) { return true; }
        var shells = __instance.shells;
        if (shells == null || shells.Count == 0) { return true; }
        int starId = shells[0].dysonSphere.starData.id;
        if (!shellStarsSnapshot.Contains(starId)) { return true; }
        long space = 0;
        lock (Sync) {
            for (int i = 0; i < shells.Count; i++) {
                DysonShell shell = shells[i];
                int index = shell.nodeIndexMap[__instance.id];
                long free = shell.cellPointMax - shell.cellPoint;
                if (Shells.TryGetValue((starId, shell.layerId, shell.id), out ShellRecord record)) {
                    free -= (long)record.Quota * matrixIds.Length - record.TotalCount;
                }
                int pending = 0;
                var nodes = shell.nodes;
                for (int n = 0; n < nodes.Count; n++) { pending += nodes[n].cpOrdered; }
                space += Math.Max(0, Math.Min(free - pending,
                    (shell.vertsqOffset[index + 1] - shell.vertsqOffset[index]) * shell.cpPerVertex - shell.nodecps[index]));
            }
        }
        return space > 0;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DysonNode), nameof(DysonNode.ConstructCp))]
    private static void SelectOrdinaryShell(DysonNode __instance) {
        if (shellRecordCount == 0) { return; }
        var shells = __instance.shells;
        if (shells == null || shells.Count == 0 || !shellStarsSnapshot.Contains(shells[0].dysonSphere.starData.id)) { return; }
        for (int i = 0; i < shells.Count; i++) {
            int turn = (__instance.shellTurn + i) % shells.Count;
            DysonShell shell = shells[turn];
            int index = shell.nodeIndexMap[__instance.id];
            if (OrdinaryCellAllowed(shell) && shell.nodecps[index] < (shell.vertsqOffset[index + 1] - shell.vertsqOffset[index]) * shell.cpPerVertex) {
                __instance.shellTurn = turn; return;
            }
        }
    }

    internal static void ApplyCell(int star, int layerId, int shellId, int index, int count) {
        DysonSphere sphere = Sphere(star);
        if (sphere == null || !NebulaMultiplayerModAPI.IsClient) { return; }
        lock (sphere.dysonSphere_mx) {
            DysonSphereLayer layer = sphere.GetLayer(layerId);
            DysonShell shell = layer != null && shellId > 0 && shellId < layer.shellCursor ? layer.shellPool[shellId] : null;
            if (shell?.id != shellId || index < 0 || index >= shell.nodecps.Length - 1
                || count > (shell.vertsqOffset[index + 1] - shell.vertsqOffset[index]) * shell.cpPerVertex) { return; }
            constructingSail = true;
            try { while (shell.nodecps[index] < count && shell.Construct(index)) { } }
            finally { constructingSail = false; }
            foreach (DysonNode node in shell.nodes) { node.RecalcCpReq(); }
            sphere.needRecalculatePower = true;
        }
    }

    /// <summary>返回恒星类型对所属星系丰碑结晶产能的倍率。</summary>
    internal static double GetStarWeight(int starId) {
        StarData star = GameMain.galaxy?.StarById(starId);
        if (star == null || star.type != EStarType.GiantStar) { return 1d; }
        if (star.spectr <= ESpectrType.K) { return 4d; }
        return star.spectr is ESpectrType.B or ESpectrType.O ? 2d : 1d;
    }

    private static void RefreshConstruction(double external) {
        RefreshStructuresBuffer.Clear();
        RemoveStructureKeysBuffer.Clear();
        foreach (var pair in Structures) {
            var key = pair.Key;
            DysonSphereLayer layer = Sphere(key.Star)?.GetLayer(key.Layer);
            int built = 0;
            if (layer != null && key.Kind == 0 && key.Id < layer.nodeCursor) {
                DysonNode node = layer.nodePool[key.Id];
                if (node?.id == key.Id) { built = node.sp; }
            } else if (layer != null && key.Kind == 1 && key.Id < layer.frameCursor) {
                DysonFrame frame = layer.framePool[key.Id];
                if (frame?.id == key.Id) { built = frame.spA + frame.spB; }
            }
            if (built == 0) {
                if (!NebulaMultiplayerModAPI.IsClient) { RemoveStructureKeysBuffer.Add(key); }
                continue;
            }
            RefreshStructuresBuffer.TryGetValue(key.Star, out long total);
            RefreshStructuresBuffer[key.Star] = total + Math.Min(built, pair.Value);
        }
        bool snapshotChanged = false;
        if (RemoveStructureKeysBuffer.Count > 0) {
            for (int i = 0; i < RemoveStructureKeysBuffer.Count; i++) { Structures.Remove(RemoveStructureKeysBuffer[i]); }
            dirty = true;
            snapshotChanged = true;
        }

        foreach (var dict in RefreshSailsBuffer.Values) { dict.Clear(); }
        RemoveShellKeysBuffer.Clear();
        foreach (var pair in Shells) {
            var key = pair.Key;
            DysonSphereLayer layer = Sphere(key.Star)?.GetLayer(key.Layer);
            DysonShell shell = layer != null && key.Id < layer.shellCursor ? layer.shellPool[key.Id] : null;
            if (shell?.id != key.Id) {
                if (!NebulaMultiplayerModAPI.IsClient) { RemoveShellKeysBuffer.Add(key); }
                continue;
            }
            if (!RefreshSailsBuffer.TryGetValue(key.Star, out var counts)) { RefreshSailsBuffer.Add(key.Star, counts = []); }
            foreach (var amount in pair.Value.Counts) {
                counts.TryGetValue(amount.Key, out long total); counts[amount.Key] = total + amount.Value;
            }
        }
        if (RemoveShellKeysBuffer.Count > 0) {
            for (int i = 0; i < RemoveShellKeysBuffer.Count; i++) { Shells.Remove(RemoveShellKeysBuffer[i]); }
            dirty = true;
            snapshotChanged = true;
        }
        if (snapshotChanged) { PublishSnapshotsUnlocked(); }

        long totalSets = 0;
        long totalStructures = 0;
        double totalMaterialRate = 0d;
        double relicMultiplier = RelicBonuses.MonumentRateMultiplier;
        var snapshots = new List<MonumentStarSnapshot>(MonumentStars.Count);
        foreach (int starId in MonumentStars.OrderBy(id => id)) {
            StarData star = GameMain.galaxy?.StarById(starId);
            if (star == null) { continue; }
            RefreshStructuresBuffer.TryGetValue(starId, out long structures);
            RefreshSailsBuffer.TryGetValue(starId, out var counts);
            var sails = new Dictionary<int, long>(matrixIds.Length);
            // 同量时以结构容量优先，否则按目录顺序保留第一个短板。
            long bottleneckCount = structures * 10L;
            int bottleneckMatrixId = 0;
            foreach (int matrixId in matrixIds) {
                long count = counts != null && counts.TryGetValue(matrixId, out long amount) ? amount : 0L;
                sails.Add(matrixId, count);
                if (count < bottleneckCount) {
                    bottleneckCount = count;
                    bottleneckMatrixId = matrixId;
                }
            }
            long sets = matrixIds.Length == 0 ? 0L : bottleneckCount;
            double weight = GetStarWeight(starId);
            double rate = sets * weight * 0.02d * external * relicMultiplier / 60d;
            snapshots.Add(new MonumentStarSnapshot(starId, star.displayName, weight, structures, sets, rate * 60d,
                bottleneckMatrixId, bottleneckCount, new ReadOnlyDictionary<int, long>(sails)));
            totalStructures += structures;
            totalSets += sets;
            totalMaterialRate += rate;
        }
        starSnapshots = snapshots.AsReadOnly();
        structureCount = totalStructures;
        effectiveSets = totalSets;
        MaterialRate = totalMaterialRate;
    }

    private static void RemovePart(int star, int layer, int kind, int id) {
        if (kind == 2 ? shellRecordCount == 0 : !hasConstructionStars) { return; }
        lock (Sync) {
            bool removed = kind == 2 ? Shells.Remove((star, layer, id)) : Structures.Remove((star, layer, kind, id));
            if (removed) {
                dirty = true;
                PublishSnapshotsUnlocked();
            }
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DysonSphereLayer), nameof(DysonSphereLayer.RemoveDysonNode))]
    private static void RemoveNode(DysonSphereLayer __instance, int nodeId) => RemovePart(__instance.starData.id, __instance.id, 0, nodeId);
    [HarmonyPostfix]
    [HarmonyPatch(typeof(DysonSphereLayer), nameof(DysonSphereLayer.RemoveDysonFrame))]
    private static void RemoveFrame(DysonSphereLayer __instance, int frameId) => RemovePart(__instance.starData.id, __instance.id, 1, frameId);
    [HarmonyPostfix]
    [HarmonyPatch(typeof(DysonSphereLayer), nameof(DysonSphereLayer.RemoveDysonShell))]
    private static void RemoveShell(DysonSphereLayer __instance, int shellId) => RemovePart(__instance.starData.id, __instance.id, 2, shellId);
    [HarmonyPrefix]
    [HarmonyPatch(typeof(DysonSphere), nameof(DysonSphere.RemoveLayer), [typeof(DysonSphereLayer)])]
    private static void RemoveLayer(DysonSphere __instance, DysonSphereLayer layer) {
        if (layer == null || (!hasConstructionStars && shellRecordCount == 0)) { return; }
        lock (Sync) {
            bool removed = false;
            foreach (var key in Structures.Keys.Where(key => key.Star == __instance.starData.id && key.Layer == layer.id).ToArray()) { Structures.Remove(key); removed = true; }
            foreach (var key in Shells.Keys.Where(key => key.Star == __instance.starData.id && key.Layer == layer.id).ToArray()) { Shells.Remove(key); removed = true; }
            if (removed) {
                dirty = true;
                PublishSnapshotsUnlocked();
            }
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DysonSphere), nameof(DysonSphere.RemoveLayer), [typeof(int)])]
    private static void RemoveLayerById(DysonSphere __instance, int id) => RemoveLayer(__instance, __instance.GetLayer(id));

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(DysonSphere), nameof(DysonSphere.BeforeGameTick))]
    private static void DysonSphere_BeforeGameTick_Postfix(DysonSphere __instance) {
        // 分馏丰碑星系仅产出丰碑结晶预算，不向普通戴森球电网或临界光子提供戴森能量。
        if (__instance?.starData != null && IsMonumentStar(__instance.starData.id)) {
            __instance.energyGenCurrentTick = 0L;
        }
    }

    private static void ExportMonumentStars(BinaryWriter writer) =>
        writer.WriteList(MonumentStars.OrderBy(id => id).ToArray(), (w, star) => w.Write(star));

    private static void ImportMonumentStars(BinaryReader reader) => reader.ReadList(r => {
        int star = r.ReadInt32();
        if (star <= 0) { throw new InvalidDataException("丰碑星系身份无效。"); }
        MonumentStars.Add(star);
    }, 100000);

    /// <summary>旧 3.0 存档无 MonumentStars 子块时，自动将已有丰碑构件的星系升级为丰碑星系。</summary>
    private static void EnsureLegacyMonumentStars() {
        foreach (var key in Structures.Keys) { MonumentStars.Add(key.Star); }
        foreach (var key in Shells.Keys) { MonumentStars.Add(key.Star); }
    }

    private static void ExportStructures(BinaryWriter writer) => writer.WriteList(Structures, (w, pair) => w.WriteBlocks(
        ("Identity", f => { f.Write(pair.Key.Star); f.Write(pair.Key.Layer); f.Write(pair.Key.Kind); f.Write(pair.Key.Id); }),
        ("Count", f => f.Write(pair.Value))));

    private static void ImportStructures(BinaryReader reader) => reader.ReadList(r => {
        (int Star, int Layer, int Kind, int Id) key = default; int count = 0;
        r.ReadBlocks(("Identity", f => key = (f.ReadInt32(), f.ReadInt32(), f.ReadInt32(), f.ReadInt32())), ("Count", f => count = f.ReadInt32()));
        if (key.Star <= 0 || key.Layer is < 1 or > 10 || key.Kind is < 0 or > 1 || key.Id <= 0 || count <= 0) { throw new InvalidDataException("丰碑结构身份无效。"); }
        Structures.Add(key, count);
    }, 1000000);

    private static void ExportShells(BinaryWriter writer) => writer.WriteList(Shells, (w, pair) => w.WriteBlocks(
        ("Identity", f => { f.Write(pair.Key.Star); f.Write(pair.Key.Layer); f.Write(pair.Key.Id); }),
        ("Quota", f => f.Write(pair.Value.Quota)),
        ("Counts", f => f.WriteList(pair.Value.Counts, (entry, amount) => { entry.Write(amount.Key); entry.Write(amount.Value); }))));

    private static void ImportShells(BinaryReader reader) => reader.ReadList(r => {
        (int Star, int Layer, int Id) key = default; ShellRecord record = new();
        r.ReadBlocks(
            ("Identity", f => key = (f.ReadInt32(), f.ReadInt32(), f.ReadInt32())),
            ("Quota", f => record.Quota = f.ReadInt32()),
            ("Counts", f => f.ReadList(entry => {
                int matrix = entry.ReadInt32(), count = entry.ReadInt32();
                if (Array.BinarySearch(matrixIds, matrix) < 0 || count < 0) { throw new InvalidDataException("丰碑构件来源无效。"); }
                record.Counts.Add(matrix, count);
                record.TotalCount += count;
            }, 12000)));
        if (key.Star <= 0 || key.Layer is < 1 or > 10 || key.Id <= 0 || record.Quota <= 0
            || record.Counts.Values.Any(count => count > record.Quota)) { throw new InvalidDataException("丰碑球壳配额无效。"); }
        Shells.Add(key, record);
    }, 1000000);
}
