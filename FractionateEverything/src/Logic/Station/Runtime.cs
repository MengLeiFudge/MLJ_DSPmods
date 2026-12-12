using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using FE.Logic.Civilization;
using FE.Logic.DataCenter;
using FE.Configuration;
using HarmonyLib;
using static FE.Logic.Items.ItemManager;
using static FE.Logic.DataCenter.DataCenterInventory;
using static FE.Utils.Utils;

namespace FE.Logic.Station;

/// <summary>
/// 物流交互站上传下载同步、目标数量与耗电运行逻辑。
/// </summary>
public static partial class StationManager {
    /// <summary>交互站逻辑更新周期（每30帧更新一次）</summary>
    private static int updateTick = 30;
    /// <summary>每种物品在数据中心"有限上传"模式下的目标存储数量</summary>
    private static readonly int[] itemModSaveCount = new int[12000];

    /// <summary>
    /// 预计算每种物品在数据中心的“有限上传”目标数量。
    /// </summary>
    public static void CalculateItemModSaveCount() {
        // 遍历所有物品，计算每种物品在数据中心的目标存储数量
        foreach (var item in LDB.items.dataArray) {
            if (item.BuildMode != 0) {
                // 建筑沿用十组目标；普通物品统一读取启动时完成的估值表。
                itemModSaveCount[item.ID] = Math.Max(1, item.StackSize) * 10;
            } else {
                // 非建筑物品：按价值对数压低有限上传目标，避免高价值物品目标数过低。
                itemModSaveCount[item.ID] = CalculateLimitedUploadTarget(itemValue[item.ID]);
            }
        }
    }

    private static int CalculateLimitedUploadTarget(float value) {
        if (value <= 0 || value >= maxValue) {
            return 0;
        }

        double divisor = Math.Log10(value + 1);
        if (divisor <= 0) {
            return 100000;
        }

        return Math.Min((int)(100000 / divisor), 100000);
    }

    private static PrefabDesc planetaryStationPrefab;
    private static PrefabDesc interstellarStationPrefab;

    private static PrefabDesc GetInteractionStationPrefab(int buildingID) {
        if (buildingID == IFE行星内物流交互站) {
            return planetaryStationPrefab ??= LDB.items.Select(IFE行星内物流交互站)?.prefabDesc;
        }
        if (buildingID == IFE星际物流交互站) {
            return interstellarStationPrefab ??= LDB.items.Select(IFE星际物流交互站)?.prefabDesc;
        }
        return LDB.items.Select(buildingID)?.prefabDesc;
    }

    private static void EnsureInteractionStationState(PlanetFactory factory, StationComponent station, int buildingID) {
        if (factory == null || station?.storage == null || station.priorityLocks == null) {
            return;
        }

        PrefabDesc prefabDesc = GetInteractionStationPrefab(buildingID);
        if (prefabDesc == null) {
            return;
        }

        if (prefabDesc.stationMaxItemKinds > station.storage.Length) {
            // 旧存档和“先放小塔再升级”的路径可能保留旧数组长度，这里只扩容不收缩，避免丢槽位数据。
            Array.Resize(ref station.storage, prefabDesc.stationMaxItemKinds);
            Array.Resize(ref station.priorityLocks, prefabDesc.stationMaxItemKinds);
        }

        station.energyMax = prefabDesc.stationMaxEnergyAcc;
        if (station.energy > station.energyMax) {
            station.energy = station.energyMax;
        }

        if (station.pcId <= 0 || station.pcId >= factory.powerSystem.consumerPool.Length) {
            return;
        }

        long minChargePower = prefabDesc.workEnergyPerTick / 2;
        long maxChargePower = prefabDesc.workEnergyPerTick * 5;
        ref PowerConsumerComponent powerConsumer = ref factory.powerSystem.consumerPool[station.pcId];
        powerConsumer.workEnergyPerTick =
            Math.Max(minChargePower, Math.Min(maxChargePower, powerConsumer.workEnergyPerTick));
    }

    /// <summary>按星球 ID 防止同一行星在同一 tick 被重复处理（避免 stationPool 扩容导致旧数组引用滞留内存）。</summary>
    private static readonly ConcurrentDictionary<int, long> lastTickDic = [];
    /// <summary>按星球 ID 复用交互站扫描缓冲，避免 30 帧热路径重复分配列表。</summary>
    private static readonly ConcurrentDictionary<int, List<StationComponent>> stationBufferDic = [];
    /// <summary>按星球 ID 复用本轮请求缓冲，只均分一次电量，不为未用份额追加传输。</summary>
    private static readonly ConcurrentDictionary<int, List<(int Slot, int Target, ECapacityMode Capacity)>> transferBufferDic = [];

    /// <summary>在行星运输周期内按自定义规则处理交互站的上传下载</summary>
    /// <param name="__instance">PlanetTransport 实例</param>
    /// <param name="time">当前游戏 tick 时间</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(PlanetTransport), nameof(PlanetTransport.GameTick))]
    public static void PlanetTransportGameTickPostPatch(PlanetTransport __instance, long time) {
        int planetId = __instance?.planet?.id ?? __instance?.factory?.planetId ?? 0;
        // 星球保持 30 帧周期，按 ID 错开运行帧，分散同一帧的站点扫描开销。
        if (planetId <= 0
            || (time + planetId * 7L) % updateTick != 3L
            || FE.Compatibility.Nebula.NebulaMultiplayerModAPI.IsClient) {
            return;
        }

        try {
            // 避免同一帧内多次处理
            if (lastTickDic.TryGetValue(planetId, out long lastTick) && lastTick == time) {
                return;
            }

            lastTickDic[planetId] = time;
            List<StationComponent> stations = stationBufferDic.GetOrAdd(planetId, static _ => []);
            lock (stations) {
                // 获取所有的交互站后，执行随机排序，让每个塔都有机会拿到物品
                stations.Clear();
                for (int index = 1; index < __instance.stationCursor; ++index) {
                    StationComponent stationComponent = __instance.stationPool[index];
                    if (stationComponent == null || stationComponent.id != index) {
                        continue;
                    }

                    int buildingID = __instance.factory.entityPool[stationComponent.entityId].protoId;
                    if (buildingID == IFE行星内物流交互站 || buildingID == IFE星际物流交互站) {
                        EnsureInteractionStationState(__instance.factory, stationComponent, buildingID);
                        stations.Add(stationComponent);
                    }
                }

                // 使用线程安全的 Fisher-Yates 洗牌算法进行真正的随机排序
                for (int i = stations.Count - 1; i > 0; i--) {
                    int j = GetRandInt(0, i + 1);
                    (stations[i], stations[j]) = (stations[j], stations[i]);
                }

                int downloadStep = ModSettings.GetThresholdStep(ModSettings.DownloadThreshold);
                int uploadStep = Math.Max(downloadStep, ModSettings.GetThresholdStep(ModSettings.UploadThreshold));
                var requests = transferBufferDic.GetOrAdd(planetId, static _ => []);
                foreach (StationComponent stationComponent in stations) {
                    requests.Clear();
                    int stationBuildingId = __instance.factory.entityPool[stationComponent.entityId].protoId;
                    for (int i = 0; i < stationComponent.storage.Length; i++) {
                        ref StationStore store = ref stationComponent.storage[i];
                        if (!IsUploadableItem(store.itemId)) { continue; }
                        GetSlotModesReadOnly(planetId, stationComponent.entityId, i,
                            out ETransferMode mode, out ECapacityMode capacity);
                        int target = store.count;
                        // 两个阈值都向下取整为件数，避免同档时在非整除容量上反复取放。
                        int uploadTarget = (int)((long)store.max * uploadStep / ModSettings.ThresholdStepCount);
                        int downloadTarget = (int)((long)store.max * downloadStep / ModSettings.ThresholdStepCount);
                        // 双向开启时仍优先上传，每槽每轮只执行一个方向。
                        if (mode is ETransferMode.Sync or ETransferMode.Upload && store.count > uploadTarget) {
                            target -= GetUploadTransferCount(store, uploadTarget, capacity);
                        } else if (mode is ETransferMode.Sync or ETransferMode.Download
                                   && store.totalSupplyCount < downloadTarget) {
                            int need = Math.Max(0, downloadTarget - store.count);
                            target += (int)Math.Min(need, GetModDataItemCountFast(store.itemId));
                        }
                        if (target != store.count) { requests.Add((i, target, capacity)); }
                    }
                    if (requests.Count == 0) { continue; }
                    long budget = Math.Max(0L, stationComponent.energy) / requests.Count;
                    foreach (var request in requests) {
                        stationComponent.SetTargetCount(planetId, stationBuildingId, request.Slot, request.Target, budget, request.Capacity);
                    }
                }
            }
        }
        catch (Exception ex) {
            LogError(ex);
        }
    }

    /// <summary>按可用电量裁剪槽位目标数量，并按实际搬运数量结算耗电。</summary>
    /// <param name="stationComponent">发起上传或下载的交互站。</param>
    /// <param name="planetId">实际站点所在星球。</param>
    /// <param name="buildingId">当前站点建筑原型物品 ID。</param>
    /// <param name="index">物品槽位的零基索引。</param>
    /// <param name="targetCount">槽位期望保留的物品数量。</param>
    /// <param name="maxSlotEnergy">本轮分配给该槽位的电量上限，单位 J。</param>
    private static void SetTargetCount(this StationComponent stationComponent, int planetId, int buildingId,
        int index, int targetCount, long maxSlotEnergy, ECapacityMode capacityMode = ECapacityMode.Limited) {
        ref StationStore store = ref stationComponent.storage[index];
        if (store.count == targetCount || !IsUploadableItem(store.itemId)) {
            return;
        }

        // 单件耗电（J）为物品价值的平方根乘以 10000 和当前建筑类型的交互耗电倍率。
        double efficiencyMultiplier = GrowthTechnologyManager.SubspaceEnergyRatio;
        double cost = Math.Sqrt(itemValue[store.itemId]) * 10000
                      * GetInteractEnergyRatio(buildingId) * efficiencyMultiplier;
        if (cost < 0 || double.IsNaN(cost) || double.IsInfinity(cost)) {
            return;
        }

        long budget = Math.Max(0L, Math.Min(maxSlotEnergy, stationComponent.energy));
        bool download = store.count < targetCount;
        int count = download ? targetCount - store.count : store.count - targetCount;
        if (cost > 0) {
            count = (int)Math.Min(count, Math.Floor(budget / cost));
        }
        if (count <= 0) {
            return;
        }

        if (download) {
            // 将数据中心的物品下载到交互站，按实际取出的数量计费。
            count = TakeItemFromModData(store.itemId, count, out int inc);
            store.count += count;
            store.inc += inc;
            AbilityTasks.RecordStationTransfer(planetId, stationComponent.entityId, store.itemId, count, true);
        } else {
            // 将交互站的物品上传到亚空间；容量竞争导致部分接收时把未接收部分放回槽位。
            int offeredCount = count;
            int offeredInc = store.count <= 0 ? 0 : split_inc(ref store.count, ref store.inc, offeredCount);
            StorageReceipt receipt = DataCenterUploadRouter.UploadFromStation(store.itemId, offeredCount, offeredInc,
                capacityMode != ECapacityMode.Limited, itemModSaveCount[store.itemId]);
            int acceptedCount = (int)receipt.Accepted;
            if (acceptedCount < offeredCount) {
                store.count += (int)receipt.Rejected;
                store.inc += (int)receipt.RejectedInc;
            }
            count = acceptedCount;
            AbilityTasks.RecordStationTransfer(planetId, stationComponent.entityId, store.itemId, (int)receipt.Stored, false);
        }

        if (count <= 0) {
            return;
        }
        double spent = Math.Ceiling(cost * count);
        // 先限制预算再转 long，避免 long.MaxValue 转 double 后舍入到 2^63 导致溢出。
        stationComponent.energy -= spent >= budget ? budget : (long)spent;
    }

    /// <summary>
    /// 计算上传模式下本槽位本轮允许搬运到数据中心的数量。
    /// </summary>
    private static int GetUploadTransferCount(in StationStore store, int uploadTarget,
        ECapacityMode capacityMode) {
        int transferCount = store.count - uploadTarget;

        if (capacityMode != ECapacityMode.Limited) { return transferCount; }
        long target = Math.Min(GetItemCapacity(store.itemId), itemModSaveCount[store.itemId]);
        long remaining = Math.Max(0L, target - GetModDataItemCountFast(store.itemId));
        return (int)Math.Min(transferCount, remaining);
    }
}
