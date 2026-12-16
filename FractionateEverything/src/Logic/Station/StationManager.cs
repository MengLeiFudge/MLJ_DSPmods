using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FE.Logic.Station.Definitions;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Logic.Station;

/// <summary>
/// 物流交互站管理器。
/// 负责交互站原型注册、固定运行属性、与数据中心的物品同步及槽位模式持久化。
/// </summary>
public static partial class StationManager {
    private const int MaximumStationStateCount = 1000000;
    private const int MaximumStationSlotCount = 64;

    /// <summary>
    /// 注册两类物流交互站原型。
    /// </summary>
    public static void AddStations() {
        PlanetaryInteractionStation.Create();
        InterstellarInteractionStation.Create();
    }

    /// <summary>
    /// 设置物流交互站材质与颜色。
    /// </summary>
    public static void SetStationMaterial() {
        PlanetaryInteractionStation.SetMaterial();
        InterstellarInteractionStation.SetMaterial();
    }

    // 两种交互站共用原版预制体，单独构建材质数组以免改动原站。
    internal static void ApplyStationMaterial(ModelProto model, Color color) {
        var prefab = model.prefabDesc;
        Material[] source = prefab.lodMaterials[0];
        Material main = new(source[0]) { color = color };
        prefab.materials = [main];
        prefab.lodMaterials = [[main, source[1]], null, null, null];
    }

    /// <summary>
    /// 刷新物流交互站血量与能耗。
    /// </summary>
    public static void UpdateHpAndEnergy() {
        PlanetaryInteractionStation.UpdateHpAndEnergy();
        InterstellarInteractionStation.UpdateHpAndEnergy();
    }

    /// <summary>
    /// 判断建筑物品 ID 是否为物流交互站（行星内或星际）。
    /// </summary>
    public static bool IsInteractionStation(int buildingID) =>
        buildingID is IFE行星内物流交互站 or IFE星际物流交互站;

    /// <summary>
    /// 读取物流交互站由全局堆叠科技允许的最大堆叠数。
    /// </summary>
    public static int GetInteractionStationMaxStack() => PlanetaryInteractionStation.MaxStack;

    /// <summary>
    /// 按建筑物品 ID 直接读取交互能耗倍率（热路径免 LDB 查询）。
    /// </summary>
    public static float GetInteractEnergyRatio(int buildingID) => buildingID switch {
        IFE行星内物流交互站 => PlanetaryInteractionStation.InteractEnergyRatio,
        IFE星际物流交互站 => InterstellarInteractionStation.InteractEnergyRatio,
        _ => 1.0f
    };

    /// <summary>
    /// 读取物流交互站当前允许的处理堆叠上限；该值来自全局堆叠科技，不属于建筑等级。
    /// </summary>
    public static int MaxStack(this ItemProto building) {
        return building.ID switch {
            IFE行星内物流交互站 => PlanetaryInteractionStation.MaxStack,
            IFE星际物流交互站 => InterstellarInteractionStation.MaxStack,
            _ => 1
        };
    }

    /// <summary>
    /// 读取物流交互站的固定交互能耗倍率。
    /// </summary>
    public static float InteractEnergyRatio(this ItemProto building) =>
        GetInteractEnergyRatio(building?.ID ?? 0);

    public static void Import(BinaryReader r) {
        slotTransferMode.Clear();
        slotCapacityMode.Clear();
        hasLegacyUnscopedKeys = false;
        bool hasV2 = false;
        bool sawUnscopedLegacyKey = false;
        r.ReadBlocks(
            ("SlotModesV2", br => {
                hasV2 = true;
                slotTransferMode.Clear();
                slotCapacityMode.Clear();
                br.ReadList(stationReader => {
                    int planetId = 0;
                    int entityId = 0;
                    var transferDict = new ConcurrentDictionary<int, ETransferMode>();
                    var capacityDict = new ConcurrentDictionary<int, ECapacityMode>();
                    stationReader.ReadBlocks(
                        ("Identity", field => {
                            planetId = field.ReadInt32();
                            entityId = field.ReadInt32();
                        }),
                        ("Slots", field => field.ReadList(slotReader => {
                            int slotIndex = slotReader.ReadInt32();
                            int transfer = slotReader.ReadInt32();
                            int capacity = slotReader.ReadInt32();
                            if (slotIndex is >= 0 and < MaximumStationSlotCount) {
                                transferDict[slotIndex] = NormalizeTransferMode(transfer);
                                capacityDict[slotIndex] = NormalizeCapacityMode(capacity);
                            }
                        }, MaximumStationSlotCount))
                    );
                    if (entityId <= 0) {
                        return;
                    }
                    long key = GetStationKey(planetId, entityId);
                    if (planetId <= 0) {
                        sawUnscopedLegacyKey = true;
                    }
                    if (!transferDict.IsEmpty) {
                        slotTransferMode[key] = transferDict;
                    }
                    if (!capacityDict.IsEmpty) {
                        slotCapacityMode[key] = capacityDict;
                    }
                }, MaximumStationStateCount);
            }),
            ("SlotTransferMode", br => {
                if (hasV2) { return; }
                int entityCount = br.ReadInt32();
                if (entityCount < 0 || entityCount > MaximumStationStateCount) {
                    throw new InvalidDataException($"Invalid SlotTransferMode entity count: {entityCount}");
                }
                for (int i = 0; i < entityCount; i++) {
                    long key = br.ReadInt64();
                    int slotCount = br.ReadInt32();
                    if (slotCount < 0 || slotCount > MaximumStationSlotCount) {
                        throw new InvalidDataException($"Invalid SlotTransferMode slot count: {slotCount}");
                    }
                    var dict = new ConcurrentDictionary<int, ETransferMode>();
                    for (int j = 0; j < slotCount; j++) {
                        int slotIndex = br.ReadInt32();
                        ETransferMode mode = NormalizeTransferMode(br.ReadInt32());
                        if (slotIndex is >= 0 and < MaximumStationSlotCount) {
                            dict[slotIndex] = mode;
                        }
                    }
                    if (key > 0) {
                        UnpackStationKey(key, out int planetId, out _);
                        if (planetId == 0) { sawUnscopedLegacyKey = true; }
                        slotTransferMode[key] = dict;
                    }
                }
            }),
            ("SlotCapacityMode", br => {
                if (hasV2) { return; }
                int entityCount = br.ReadInt32();
                if (entityCount < 0 || entityCount > MaximumStationStateCount) {
                    throw new InvalidDataException($"Invalid SlotCapacityMode entity count: {entityCount}");
                }
                for (int i = 0; i < entityCount; i++) {
                    long key = br.ReadInt64();
                    int slotCount = br.ReadInt32();
                    if (slotCount < 0 || slotCount > MaximumStationSlotCount) {
                        throw new InvalidDataException($"Invalid SlotCapacityMode slot count: {slotCount}");
                    }
                    var dict = new ConcurrentDictionary<int, ECapacityMode>();
                    for (int j = 0; j < slotCount; j++) {
                        int slotIndex = br.ReadInt32();
                        ECapacityMode mode = NormalizeCapacityMode(br.ReadInt32());
                        if (slotIndex is >= 0 and < MaximumStationSlotCount) {
                            dict[slotIndex] = mode;
                        }
                    }
                    if (key > 0) {
                        UnpackStationKey(key, out int planetId, out _);
                        if (planetId == 0) { sawUnscopedLegacyKey = true; }
                        slotCapacityMode[key] = dict;
                    }
                }
            })
        );
        hasLegacyUnscopedKeys = sawUnscopedLegacyKey;
        MigrateLegacyStationKeysIfNeeded();
    }

    public static void Export(BinaryWriter w) {
        MigrateLegacyStationKeysIfNeeded();
        var transferSnapshot = slotTransferMode.ToArray();
        var capacitySnapshot = slotCapacityMode.ToArray();
        HashSet<long> allKeys = [];
        foreach (var kvp in transferSnapshot) { allKeys.Add(kvp.Key); }
        foreach (var kvp in capacitySnapshot) { allKeys.Add(kvp.Key); }

        List<(int PlanetId, int EntityId, List<(int Slot, int Transfer, int Capacity)> Slots)> v2Entries = [];
        foreach (long key in allKeys.OrderBy(static k => k)) {
            UnpackStationKey(key, out int planetId, out int entityId);
            if (entityId <= 0) {
                continue;
            }
            slotTransferMode.TryGetValue(key, out var tDict);
            slotCapacityMode.TryGetValue(key, out var cDict);
            HashSet<int> slotIndices = [];
            if (tDict != null) {
                foreach (var pair in tDict.ToArray()) { slotIndices.Add(pair.Key); }
            }
            if (cDict != null) {
                foreach (var pair in cDict.ToArray()) { slotIndices.Add(pair.Key); }
            }
            if (slotIndices.Count == 0) {
                continue;
            }
            List<(int Slot, int Transfer, int Capacity)> slots = new(slotIndices.Count);
            foreach (int slotIndex in slotIndices.OrderBy(static idx => idx)) {
                int transfer = tDict != null && tDict.TryGetValue(slotIndex, out ETransferMode tm)
                    ? (int)NormalizeTransferMode((int)tm)
                    : (int)ETransferMode.Sync;
                int capacity = cDict != null && cDict.TryGetValue(slotIndex, out ECapacityMode cm)
                    ? (int)NormalizeCapacityMode((int)cm)
                    : (int)ECapacityMode.Limited;
                slots.Add((slotIndex, transfer, capacity));
            }
            v2Entries.Add((planetId, entityId, slots));
        }

        w.WriteBlocks(
            ("SlotModesV2", bw => bw.WriteList(v2Entries, (stationWriter, entry) => stationWriter.WriteBlocks(
                ("Identity", field => {
                    field.Write(entry.PlanetId);
                    field.Write(entry.EntityId);
                }),
                ("Slots", field => field.WriteList(entry.Slots, (slotWriter, slot) => {
                    slotWriter.Write(slot.Slot);
                    slotWriter.Write(slot.Transfer);
                    slotWriter.Write(slot.Capacity);
                }))
            )))
        );
    }

    public static void IntoOtherSave() {
        Clear();
    }
}
