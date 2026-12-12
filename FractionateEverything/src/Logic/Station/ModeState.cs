using System;
using System.Collections.Concurrent;

namespace FE.Logic.Station;

/// <summary>
/// 物流交互站传输模式和容量模式状态管理（按 planetId + entityId 复合键隔离多星球实例）。
/// </summary>
public static partial class StationManager {
    /// <summary>
    /// 存档兼容的传输组合；界面分别控制上传与下载。
    /// </summary>
    private enum ETransferMode {
        Sync = 0,
        Upload = 1,
        Download = 2,
        Disabled = 3
    }

    /// <summary>
    /// 容量模式枚举：有限上传、无限上传。
    /// </summary>
    private enum ECapacityMode {
        Limited = 0,
        Infinite = 1
    }

    private static ETransferMode NormalizeTransferMode(int value) {
        return (uint)value <= (uint)ETransferMode.Disabled
            ? (ETransferMode)value
            : ETransferMode.Sync;
    }

    private static ECapacityMode NormalizeCapacityMode(int value) {
        return (uint)value <= (uint)ECapacityMode.Infinite
            ? (ECapacityMode)value
            : ECapacityMode.Limited;
    }

    private static readonly object legacyKeyMigrationSync = new();
    private static volatile bool hasLegacyUnscopedKeys;

    /// <summary>每个交互站实体的每个槽位的传输模式设置，键为 GetStationKey(planetId, entityId)。</summary>
    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<int, ETransferMode>> slotTransferMode = new();

    /// <summary>每个交互站实体的每个槽位的容量模式设置，键为 GetStationKey(planetId, entityId)。</summary>
    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<int, ECapacityMode>> slotCapacityMode = new();

    /// <summary>组合星球 ID 与实体 ID 生成全局唯一站点键；无星球上下文时退回正实体 ID。</summary>
    public static long GetStationKey(int planetId, int entityId) =>
        planetId > 0 ? (((long)planetId << 32) | (uint)entityId) : entityId;

    /// <summary>从工厂与站点组件生成全局唯一站点键。</summary>
    public static long GetStationKey(PlanetFactory factory, StationComponent station) =>
        station == null ? 0L : GetStationKey(factory?.planetId ?? 0, station.entityId);

    private static void UnpackStationKey(long stationKey, out int planetId, out int entityId) {
        planetId = (int)((ulong)stationKey >> 32);
        entityId = (int)(uint)stationKey;
    }

    /// <summary>
    /// 将历史无星球前缀的旧存档键一次性迁移到当前星系实际存在的交互站复合键，
    /// 既保留旧存档配置，又防止后续在其他星球新建同 entityId 交互站时误继承历史状态。
    /// </summary>
    private static void MigrateLegacyStationKeysIfNeeded(int fallbackPlanetId = 0, int fallbackEntityId = 0) {
        if (!hasLegacyUnscopedKeys) {
            return;
        }

        lock (legacyKeyMigrationSync) {
            if (!hasLegacyUnscopedKeys) {
                return;
            }

            GameData gameData = GameMain.data;
            if (gameData?.factories != null && gameData.factoryCount > 0) {
                foreach (var kvp in slotTransferMode.ToArray()) {
                    UnpackStationKey(kvp.Key, out int keyPlanetId, out int legacyEntityId);
                    if (keyPlanetId != 0 || legacyEntityId <= 0) {
                        continue;
                    }
                    for (int i = 0; i < gameData.factoryCount; i++) {
                        PlanetFactory factory = gameData.factories[i];
                        if (factory == null || !IsInteractionStation(factory, legacyEntityId, out _)) {
                            continue;
                        }
                        long scopedKey = GetStationKey(factory.planetId, legacyEntityId);
                        var targetTransfer = slotTransferMode.GetOrAdd(scopedKey,
                            static _ => new ConcurrentDictionary<int, ETransferMode>());
                        foreach (var slot in kvp.Value) {
                            targetTransfer.TryAdd(slot.Key, slot.Value);
                        }
                    }
                    slotTransferMode.TryRemove(kvp.Key, out _);
                }

                foreach (var kvp in slotCapacityMode.ToArray()) {
                    UnpackStationKey(kvp.Key, out int keyPlanetId, out int legacyEntityId);
                    if (keyPlanetId != 0 || legacyEntityId <= 0) {
                        continue;
                    }
                    for (int i = 0; i < gameData.factoryCount; i++) {
                        PlanetFactory factory = gameData.factories[i];
                        if (factory == null || !IsInteractionStation(factory, legacyEntityId, out _)) {
                            continue;
                        }
                        long scopedKey = GetStationKey(factory.planetId, legacyEntityId);
                        var targetCapacity = slotCapacityMode.GetOrAdd(scopedKey,
                            static _ => new ConcurrentDictionary<int, ECapacityMode>());
                        foreach (var slot in kvp.Value) {
                            targetCapacity.TryAdd(slot.Key, slot.Value);
                        }
                    }
                    slotCapacityMode.TryRemove(kvp.Key, out _);
                }

                hasLegacyUnscopedKeys = false;
                return;
            }

            // 若在工厂列表尚未就绪前按具体星球访问，先按单站惰性拷贝。
            if (fallbackPlanetId > 0 && fallbackEntityId > 0) {
                long legacyKey = fallbackEntityId;
                long scopedKey = GetStationKey(fallbackPlanetId, fallbackEntityId);
                if (slotTransferMode.TryGetValue(legacyKey, out var legacyTransfer)) {
                    var targetTransfer = slotTransferMode.GetOrAdd(scopedKey,
                        static _ => new ConcurrentDictionary<int, ETransferMode>());
                    foreach (var slot in legacyTransfer) {
                        targetTransfer.TryAdd(slot.Key, slot.Value);
                    }
                }
                if (slotCapacityMode.TryGetValue(legacyKey, out var legacyCapacity)) {
                    var targetCapacity = slotCapacityMode.GetOrAdd(scopedKey,
                        static _ => new ConcurrentDictionary<int, ECapacityMode>());
                    foreach (var slot in legacyCapacity) {
                        targetCapacity.TryAdd(slot.Key, slot.Value);
                    }
                }
            }
        }
    }

    private static void GetOrCreateSlotDictionaries(int planetId, int entityId,
        out ConcurrentDictionary<int, ETransferMode> transferDictionary,
        out ConcurrentDictionary<int, ECapacityMode> capacityDictionary) {
        MigrateLegacyStationKeysIfNeeded(planetId, entityId);
        long stationKey = GetStationKey(planetId, entityId);
        transferDictionary = slotTransferMode.GetOrAdd(stationKey,
            static _ => new ConcurrentDictionary<int, ETransferMode>());
        capacityDictionary = slotCapacityMode.GetOrAdd(stationKey,
            static _ => new ConcurrentDictionary<int, ECapacityMode>());
    }

    /// <summary>热路径只读查询槽位模式；未定制过模式的交互站不创建字典实例，避免默认站点内存与存档膨胀。</summary>
    private static void GetSlotModesReadOnly(int planetId, int entityId, int slotIndex,
        out ETransferMode transferMode, out ECapacityMode capacityMode) {
        MigrateLegacyStationKeysIfNeeded(planetId, entityId);
        long stationKey = GetStationKey(planetId, entityId);
        transferMode = slotTransferMode.TryGetValue(stationKey, out var transferDictionary)
                       && transferDictionary.TryGetValue(slotIndex, out ETransferMode transfer)
            ? transfer
            : ETransferMode.Sync;
        capacityMode = slotCapacityMode.TryGetValue(stationKey, out var capacityDictionary)
                       && capacityDictionary.TryGetValue(slotIndex, out ECapacityMode capacity)
            ? capacity
            : ECapacityMode.Limited;
    }

    /// <summary>读取槽位模式，用于蓝图和复制参数扩展。</summary>
    internal static bool TryGetSlotModes(int planetId, int entityId, int slotIndex,
        out int transferMode, out int capacityMode) {
        MigrateLegacyStationKeysIfNeeded(planetId, entityId);
        long stationKey = GetStationKey(planetId, entityId);
        transferMode = (int)ETransferMode.Sync;
        capacityMode = (int)ECapacityMode.Limited;
        bool hasValue = false;
        if (slotTransferMode.TryGetValue(stationKey, out ConcurrentDictionary<int, ETransferMode> transferDictionary)
            && transferDictionary.TryGetValue(slotIndex, out ETransferMode transfer)) {
            transferMode = (int)NormalizeTransferMode((int)transfer);
            hasValue = true;
        }
        if (slotCapacityMode.TryGetValue(stationKey, out ConcurrentDictionary<int, ECapacityMode> capacityDictionary)
            && capacityDictionary.TryGetValue(slotIndex, out ECapacityMode capacity)) {
            capacityMode = (int)NormalizeCapacityMode((int)capacity);
            hasValue = true;
        }
        return hasValue;
    }

    /// <summary>写入槽位模式，用于从蓝图、Q 键复制和粘贴设置恢复运行态。</summary>
    internal static void SetSlotModes(int planetId, int entityId, int slotIndex, int transferMode, int capacityMode) {
        GetOrCreateSlotDictionaries(planetId, entityId, out var transferDictionary, out var capacityDictionary);
        transferDictionary[slotIndex] = NormalizeTransferMode(transferMode);
        capacityDictionary[slotIndex] = NormalizeCapacityMode(capacityMode);
    }

    /// <summary>清理指定星球实体的槽位模式，防止同星球 entityId 复用继承旧状态，同时不影响其他星球。</summary>
    internal static void RemoveSlotModes(int planetId, int entityId) {
        MigrateLegacyStationKeysIfNeeded(planetId, entityId);
        long stationKey = GetStationKey(planetId, entityId);
        slotTransferMode.TryRemove(stationKey, out _);
        slotCapacityMode.TryRemove(stationKey, out _);
    }

    /// <summary>读取上传选项：0关闭、1有限、2无限；旧组合保留原有行为。</summary>
    internal static int GetUploadMode(int planetId, int entityId, int slot) {
        TryGetSlotModes(planetId, entityId, slot, out int transfer, out int capacity);
        return (ETransferMode)transfer is ETransferMode.Sync or ETransferMode.Upload ? capacity + 1 : 0;
    }

    /// <summary>读取独立下载开关，未配置的槽位默认开启。</summary>
    internal static bool IsDownloadEnabled(int planetId, int entityId, int slot) {
        TryGetSlotModes(planetId, entityId, slot, out int transfer, out _);
        return (ETransferMode)transfer is ETransferMode.Sync or ETransferMode.Download;
    }

    /// <summary>两套站点窗口共用的上传选项文字。</summary>
    internal static string UploadModeText(int mode) => (mode switch {
        1 => "有限上传", 2 => "无限上传", _ => "关闭上传",
    }).Translate();

    /// <summary>原版弹窗提供两个选项，按顺序显示当前上传模式以外的两项。</summary>
    internal static int GetUploadOption(int current, int option) => option >= current ? option + 1 : option;

    /// <summary>提交一个方向的修改，另一方向在主机按最新状态保留。</summary>
    internal static void ApplyModeOption(PlanetFactory factory, StationComponent station, int slot, bool upload, int option) {
        if (option is < 0 or > 1 || station == null) { return; }
        int planetId = factory?.planetId ?? 0;
        int value = upload ? GetUploadOption(GetUploadMode(planetId, station.entityId, slot), option) : option;
        FE.Compatibility.Nebula.StationModeSync.Request(factory, station, slot, upload, value);
    }

    /// <summary>应用已校验的单方向设置；存档与蓝图继续使用原有组合编码。</summary>
    internal static void ApplySlotDirection(int planetId, int entityId, int slot, bool upload, int value) {
        TryGetSlotModes(planetId, entityId, slot, out int transfer, out int capacity);
        bool send = (ETransferMode)transfer is ETransferMode.Sync or ETransferMode.Upload;
        bool receive = (ETransferMode)transfer is ETransferMode.Sync or ETransferMode.Download;
        if (upload) { send = value != 0; if (send) { capacity = value - 1; } }
        else { receive = value != 0; }
        ETransferMode mode = send ? (receive ? ETransferMode.Sync : ETransferMode.Upload)
            : receive ? ETransferMode.Download : ETransferMode.Disabled;
        SetSlotModes(planetId, entityId, slot, (int)mode, capacity);
    }

    /// <summary>
    /// 清理交互站运行态，并通知视图层安全复位已偏移弹窗（切档或导入存档时调用）。
    /// </summary>
    public static void Clear() {
        lastTickDic.Clear();
        stationBufferDic.Clear();
        transferBufferDic.Clear();
        slotTransferMode.Clear();
        slotCapacityMode.Clear();
        hasLegacyUnscopedKeys = false;
        StationWindowPresentation.ResetForSaveSwitch();
    }
}
