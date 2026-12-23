using System;
using DSPCore;
using HarmonyLib;

namespace FE.Logic.Station;

/// <summary>
/// 通过 DSPCore 蓝图参数块保存物流交互站的 FE 槽位模式，覆盖蓝图、Q 键复制建造、复制/粘贴设置与预建筑落地。
/// </summary>
public static partial class StationManager {
    private const string InteractionStationBlueprintBlockId = "fe.interaction-station";
    private const int InteractionStationParamVersion = 1;
    private const int InteractionStationParamHeaderLength = 2;
    private const int InteractionStationParamValuesPerSlot = 2;
    private const int InteractionStationParamMaxSlotCount = 32;

    /// <summary>向 DSPCore 注册物流交互站蓝图参数块。</summary>
    internal static void RegisterBlueprints(ModContext mod) {
        mod.RegisterBlueprint(InteractionStationBlueprintBlockId,
            CopyInteractionStationParams,
            ApplyInteractionStationParams,
            options => {
                options.CanPaste = CanPasteInteractionStationParams;
                options.ApplyPrebuild = ApplyInteractionStationParams;
            });
    }

    private static bool IsInteractionStation(PlanetFactory factory, int entityId, out StationComponent station) {
        station = null;
        if (factory == null
            || entityId <= 0
            || entityId >= factory.entityPool.Length
            || factory.entityPool[entityId].id != entityId) {
            return false;
        }

        int stationId = factory.entityPool[entityId].stationId;
        if (stationId <= 0
            || factory.transport == null
            || stationId >= factory.transport.stationPool.Length) {
            return false;
        }

        station = factory.transport.stationPool[stationId];
        return station != null
               && station.id == stationId
               && station.entityId == entityId
               && IsInteractionStation(factory.entityPool[entityId].protoId);
    }

    private static int[] CopyInteractionStationParams(PlanetFactory factory, int objectId) {
        if (objectId <= 0 || !IsInteractionStation(factory, objectId, out StationComponent station) || station.storage == null) {
            return null;
        }

        int planetId = factory.planetId;
        int slotCount = Math.Min(station.storage.Length, InteractionStationParamMaxSlotCount);
        int[] data = new int[InteractionStationParamHeaderLength + slotCount * InteractionStationParamValuesPerSlot];
        data[0] = InteractionStationParamVersion;
        data[1] = slotCount;
        for (int i = 0; i < slotCount; i++) {
            TryGetSlotModes(planetId, station.entityId, i, out int transferMode, out int capacityMode);
            int offset = InteractionStationParamHeaderLength + i * InteractionStationParamValuesPerSlot;
            data[offset] = transferMode;
            data[offset + 1] = capacityMode;
        }
        return data;
    }

    private static bool IsValidInteractionStationParams(int[] data) {
        if (data == null || data.Length < InteractionStationParamHeaderLength
            || data[0] != InteractionStationParamVersion) {
            return false;
        }
        int slotCount = data[1];
        return slotCount >= 0
               && slotCount <= InteractionStationParamMaxSlotCount
               && data.Length == InteractionStationParamHeaderLength + slotCount * InteractionStationParamValuesPerSlot;
    }

    private static bool CanPasteInteractionStationParams(PlanetFactory factory, int entityId, int[] data) =>
        IsInteractionStation(factory, entityId, out _) && IsValidInteractionStationParams(data);

    private static void ApplyInteractionStationParams(PlanetFactory factory, int entityId, int[] data) {
        if (!IsInteractionStation(factory, entityId, out StationComponent station)
            || !IsValidInteractionStationParams(data)) {
            return;
        }

        int maxSlotCount = Math.Min(data[1], station.storage?.Length ?? 0);
        for (int i = 0; i < maxSlotCount; i++) {
            int offset = InteractionStationParamHeaderLength + i * InteractionStationParamValuesPerSlot;
            SetSlotModes(factory.planetId, station.entityId, i, data[offset], data[offset + 1]);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.RemoveEntityWithComponents))]
    public static void PlanetFactory_RemoveEntityWithComponents_StationParams_Prefix(PlanetFactory __instance, int id) {
        if (IsInteractionStation(__instance, id, out StationComponent station)) {
            RemoveSlotModes(__instance.planetId, station.entityId);
        }
    }
}
