using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using FE.Compatibility.Mods;
using FE.Compatibility.Nebula;
using HarmonyLib;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Monument;

/// <summary>分馏丰碑星系内的射线接收站自动接收丰碑结晶并共享全档供帆预算；满仓份额不转移或积攒。</summary>
internal static class MonumentReceivers {
    private sealed class Credit { internal double Fraction; internal long LastTick = long.MinValue; }
    private static readonly object Sync = new();
    private static readonly Dictionary<(int Planet, int Entity), Credit> Credits = [];
    private static HashSet<(int Planet, int Entity)> valid = [];
    private static HashSet<(int Planet, int Entity)> refreshBuffer = [];
    private static string speedFormat;
    private static string speedText;
    private static double displayedRate = double.NaN;
    private static bool needsReceiverCleanup = true;
    private static double share;
    private static bool dirty;

    /// <summary>满接收强度下单台有效接收站的分钟份额，每刻最多填满20件缓存。</summary>
    internal static double FullStrengthRate {
        get { lock (Sync) { return valid.Count == 0 ? 0d : Math.Min(20d, share) * 3600d; } }
    }

    /// <summary>每秒建立只读候选快照，并自动校准空仓接收站与星系巨构类型的一致性。</summary>
    internal static void Refresh() {
        if (NebulaMultiplayerModAPI.IsClient) { return; }
        if (!MonumentManager.HasAnyMonumentStar && valid.Count == 0 && !needsReceiverCleanup) { return; }
        var next = refreshBuffer;
        next.Clear();
        GameData data = GameMain.data;
        if (data?.factories == null) { return; }
        needsReceiverCleanup = false;
        for (int f = 0; f < data.factoryCount; f++) {
            PlanetFactory factory = data.factories[f];
            PowerSystem power = factory?.powerSystem;
            if (power == null || factory.planet?.star == null) { continue; }
            int starId = factory.planet.star.id;
            bool monumentStar = MonumentManager.IsMonumentStar(starId);
            bool hasConstruction = monumentStar && MonumentManager.HasConstruction(starId);
            for (int id = 1; id < power.genCursor; id++) {
                ref PowerGeneratorComponent receiver = ref power.genPool[id];
                if (receiver.id != id || !receiver.gamma) { continue; }
                if (monumentStar) {
                    if (receiver.productId > 0 && receiver.productId != IFE丰碑结晶 && receiver.productCount < 1f) {
                        receiver.productId = IFE丰碑结晶;
                        receiver.productCount = 0f;
                        lock (Sync) { dirty = true; }
                    }
                    if (hasConstruction && receiver.productId == IFE丰碑结晶 && receiver.networkId > 0
                        && receiver.currentStrength > 0f) {
                        next.Add((factory.planetId, receiver.entityId));
                    }
                } else if (receiver.productId == IFE丰碑结晶) {
                    if (receiver.productCount < 1f) {
                        receiver.productId = 0;
                        receiver.productCount = 0f;
                        lock (Sync) { dirty = true; }
                    } else {
                        // 切回戴森球后保留已产结晶，等玩家取完再恢复空仓模式。
                        needsReceiverCleanup = true;
                    }
                }
            }
        }
        lock (Sync) {
            double nextShare = next.Count > 0 ? MonumentManager.MaterialRate / next.Count / 60d : 0d;
            dirty |= share != nextShare || !valid.SetEquals(next);
            refreshBuffer = valid;
            valid = next;
            if (share != nextShare) {
                share = nextShare;
                FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
            }
        }
    }

    /// <summary>星系在戴森球与分馏丰碑之间切换时，同步该星系内空仓射线接收站的产物归属。</summary>
    internal static void SyncStarReceivers(int starId) {
        needsReceiverCleanup = true;
        GameData data = GameMain.data;
        if (data?.factories == null) { return; }
        bool monumentStar = MonumentManager.IsMonumentStar(starId);
        for (int f = 0; f < data.factoryCount; f++) {
            PlanetFactory factory = data.factories[f];
            PowerSystem power = factory?.powerSystem;
            if (power == null || factory.planet?.star?.id != starId) { continue; }
            for (int id = 1; id < power.genCursor; id++) {
                ref PowerGeneratorComponent receiver = ref power.genPool[id];
                if (receiver.id != id || !receiver.gamma || receiver.productCount >= 1f) { continue; }
                if (monumentStar && receiver.productId != IFE丰碑结晶) {
                    receiver.productId = IFE丰碑结晶;
                    receiver.productCount = 0f;
                } else if (!monumentStar && receiver.productId == IFE丰碑结晶) {
                    receiver.productId = 0;
                    receiver.productCount = 0f;
                }
            }
        }
        lock (Sync) { dirty = true; }
    }

    /// <summary>新建射线接收站落在分馏丰碑星系时，默认直接接收丰碑结晶。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(PowerSystem), nameof(PowerSystem.NewGeneratorComponent))]
    private static void PowerSystem_NewGeneratorComponent_Postfix(PowerSystem __instance, PrefabDesc desc, int __result) {
        if (!desc.gammaRayReceiver || __result <= 0 || __instance?.planet?.star == null) { return; }
        if (MonumentManager.IsMonumentStar(__instance.planet.star.id)) {
            __instance.genPool[__result].productId = IFE丰碑结晶;
            __instance.genPool[__result].productCount = 0f;
        }
    }

    private static void NormalizeReceiverForStar(PlanetFactory factory, int entityId) {
        if (factory?.powerSystem == null || factory.planet?.star == null || entityId <= 0 || entityId >= factory.entityCursor
            || factory.entityPool[entityId].id != entityId) { return; }
        int genId = factory.entityPool[entityId].powerGenId;
        if (genId <= 0 || genId >= factory.powerSystem.genCursor) { return; }
        ref PowerGeneratorComponent receiver = ref factory.powerSystem.genPool[genId];
        if (receiver.id != genId || !receiver.gamma || receiver.productCount >= 1f) { return; }
        bool monumentStar = MonumentManager.IsMonumentStar(factory.planet.star.id);
        if (monumentStar) {
            if (receiver.productId > 0 && receiver.productId != IFE丰碑结晶) {
                receiver.productId = IFE丰碑结晶;
                receiver.productCount = 0f;
            }
        } else if (receiver.productId == IFE丰碑结晶) {
            int fallback = LDB.items.Select(factory.entityPool[entityId].protoId)?.prefabDesc?.powerProductId ?? 0;
            receiver.productId = fallback > 0 && GameMain.history?.ItemUnlocked(fallback) == true ? fallback : 0;
            receiver.productCount = 0f;
        }
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.ApplyPrebuildParametersToEntity))]
    private static void BuildingParameters_ApplyPrebuildParametersToEntity_Postfix(int entityId, PlanetFactory factory) =>
        NormalizeReceiverForStar(factory, entityId);

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(BuildingParameters), nameof(BuildingParameters.PasteToFactoryObject))]
    private static void BuildingParameters_PasteToFactoryObject_Postfix(int objectId, PlanetFactory factory) =>
        NormalizeReceiverForStar(factory, objectId);

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyPatch(typeof(UIPowerGeneratorWindow), nameof(UIPowerGeneratorWindow.OnGammaMode2Click))]
    private static bool UIPowerGeneratorWindow_OnGammaMode2Click_Prefix(UIPowerGeneratorWindow __instance) {
        if (__instance.generatorId <= 0 || __instance.factory?.planet?.star == null || __instance.player == null) { return true; }
        if (!MonumentManager.IsMonumentStar(__instance.factory.planet.star.id)) { return true; }
        ref PowerGeneratorComponent receiver = ref __instance.powerSystem.genPool[__instance.generatorId];
        if (receiver.id != __instance.generatorId || !receiver.gamma) { return true; }
        if (receiver.productId == IFE丰碑结晶) { return false; }
        int existingId = receiver.productId;
        int existingCount = (int)receiver.productCount;
        if (existingId != 0 && existingCount > 0) {
            int upCount = __instance.player.TryAddItemToPackage(existingId, existingCount, 0, throwTrash: true);
            UIItemup.Up(existingId, upCount);
        }
        receiver.productId = IFE丰碑结晶;
        receiver.productCount = 0f;
        __instance.menuButton.SetInfo(UIGenericMenuButton.EInfoType.Entity, __instance.factory.index, receiver.entityId, 0, 0);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyPatch(typeof(UIPowerGeneratorWindow), nameof(UIPowerGeneratorWindow.OnProductButtonClick))]
    private static bool UIPowerGeneratorWindow_OnProductButtonClick_Prefix(UIPowerGeneratorWindow __instance) {
        if (__instance.generatorId <= 0 || __instance.factory == null || __instance.player == null) { return true; }
        ref PowerGeneratorComponent receiver = ref __instance.powerSystem.genPool[__instance.generatorId];
        if (receiver.id != __instance.generatorId || receiver.productId != IFE丰碑结晶) { return true; }
        int count = (int)receiver.productCount;
        Player player = __instance.player;
        if (player.inhandItemId > 0 && player.inhandItemCount == 0) {
            UIRealtimeTip.Popup("不能手动放入物品".Translate());
            player.SetHandItems(0, 0);
        } else if (player.inhandItemId > 0 && player.inhandItemCount > 0) {
            UIRealtimeTip.Popup("不能手动放入物品".Translate());
        } else if (player.inhandItemId == 0 && player.inhandItemCount == 0 && count > 0) {
            receiver.productCount -= count;
            if (VFInput.shift || VFInput.control) {
                int upCount = player.TryAddItemToPackage(IFE丰碑结晶, count, 0, throwTrash: false);
                UIItemup.Up(IFE丰碑结晶, upCount);
            } else {
                player.SetHandItemId_Unsafe(IFE丰碑结晶);
                player.SetHandItemCount_Unsafe(count);
                player.SetHandItemInc_Unsafe(0);
            }
        }
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(UIPowerGeneratorWindow), nameof(UIPowerGeneratorWindow._OnUpdate))]
    private static void UIPowerGeneratorWindow_OnUpdate_Postfix(UIPowerGeneratorWindow __instance) {
        if (__instance.factory?.planet?.star == null || __instance.generatorId <= 0
            || __instance.generatorId >= __instance.powerSystem.genCursor) { return; }
        ref PowerGeneratorComponent receiver = ref __instance.powerSystem.genPool[__instance.generatorId];
        if (receiver.id != __instance.generatorId || !receiver.gamma) { return; }
        bool monumentStar = MonumentManager.IsMonumentStar(__instance.factory.planet.star.id);
        bool isCrystal = receiver.productId == IFE丰碑结晶;
        if (!monumentStar && !isCrystal) { return; }
        if (monumentStar) {
            MoreMegaStructure.EnsureDefaultReceiverButtonsVisible();
            __instance.gammaMode2Button.button.interactable = true;
            __instance.gammaMode1Button.highlighted = receiver.productId == 0;
            __instance.gammaMode2Button.highlighted = isCrystal;
            string title = "FE.Monument.Title".Translate();
            if (__instance.gammaDysonText.text != title) { __instance.gammaDysonText.text = title; }
        }
        if (isCrystal) {
            ItemProto crystal = LDB.items.Select(IFE丰碑结晶);
            __instance.productIcon.sprite = crystal?.iconSprite;
            __instance.productIcon.enabled = crystal != null;
            __instance.productUIButton.tips.itemId = crystal?.ID ?? 0;
            __instance.productButton.interactable = crystal != null;
            bool full = receiver.productCount >= 20f;
            string text;
            if (full) {
                text = "产物堆积".Translate();
            } else {
                string format = "FE.Monument.PerMinute".Translate();
                double rate = GetRate(__instance.factory.planetId, receiver.entityId);
                if (displayedRate != rate || speedFormat != format) {
                    speedText = string.Format(format, rate);
                    speedFormat = format;
                    displayedRate = rate;
                }
                text = speedText;
            }
            if (__instance.productSpeedText.text != text) { __instance.productSpeedText.text = text; }
            Color color = full ? __instance.powerColor2 : __instance.powerColor0;
            if (__instance.productSpeedText.color != color) { __instance.productSpeedText.color = color; }
            if (__instance.gammaReqText.text != "—") { __instance.gammaReqText.text = "—"; }
        }
    }

    /// <summary>普通接收站仍取原版能量/热值；专属材料只消费分到本台的预算。</summary>
    private static double Yield(ref PowerGeneratorComponent receiver, PlanetFactory factory) {
        if (receiver.productId != IFE丰碑结晶) { return (double)receiver.capacityCurrentTick / receiver.productHeat; }
        if (NebulaMultiplayerModAPI.IsClient || receiver.networkId <= 0 || receiver.currentStrength <= 0f) { return 0d; }
        var key = (factory.planetId, receiver.entityId);
        lock (Sync) {
            if (!valid.Contains(key) || share <= 0d) { return 0d; }
            if (!Credits.TryGetValue(key, out Credit credit)) { Credits.Add(key, credit = new()); }
            if (credit.LastTick == GameMain.gameTick) { return 0d; }
            credit.LastTick = GameMain.gameTick;
            double accumulated = credit.Fraction + share * Math.Min(1d, receiver.currentStrength);
            double whole = Math.Floor(accumulated);
            credit.Fraction = accumulated - whole;
            if (whole > 0d) { dirty = true; }
            return Math.Min(whole, Math.Max(0d, 20d - receiver.productCount));
        }
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(PowerGeneratorComponent), nameof(PowerGeneratorComponent.GameTick_Gamma))]
    private static IEnumerable<CodeInstruction> PowerGeneratorComponent_GameTick_Gamma_Transpiler(IEnumerable<CodeInstruction> instructions) {
        var matcher = new CodeMatcher(instructions);
        matcher.MatchForward(false,
            new CodeMatch(OpCodes.Ldarg_0), new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(PowerGeneratorComponent), nameof(PowerGeneratorComponent.capacityCurrentTick))),
            new CodeMatch(OpCodes.Conv_R8), new CodeMatch(OpCodes.Ldarg_0),
            new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(PowerGeneratorComponent), nameof(PowerGeneratorComponent.productHeat))),
            new CodeMatch(OpCodes.Conv_R8), new CodeMatch(OpCodes.Div));
        if (matcher.IsInvalid) { throw new InvalidOperationException("丰碑接收站未匹配原版产量计算。"); }
        var labels = matcher.Instruction.labels.ToArray();
        matcher.RemoveInstructions(7).Insert(new CodeInstruction(OpCodes.Ldarg_0).WithLabels(labels),
            new CodeInstruction(OpCodes.Ldarg_S, (byte)4), new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MonumentReceivers), nameof(Yield))));
        return matcher.InstructionEnumeration();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PowerGeneratorComponent), nameof(PowerGeneratorComponent.EnergyCap_Gamma_Req))]
    private static void PowerGeneratorComponent_EnergyCap_Gamma_Req_Postfix(ref PowerGeneratorComponent __instance, ref long __result) {
        if (__instance.productId == IFE丰碑结晶) { __result = 0; }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyPatch(typeof(PowerGeneratorComponent), nameof(PowerGeneratorComponent.EnergyCap_Gamma))]
    private static bool PowerGeneratorComponent_EnergyCap_Gamma_Prefix(ref PowerGeneratorComponent __instance, ref long __result) {
        if (__instance.productId != IFE丰碑结晶) { return true; }
        // 丰碑有独立供帆预算，不请求普通戴森能量，也不因普通戴森供给为零抑制接收预热。
        __instance.capacityCurrentTick = (long)(__instance.currentStrength * __instance.genEnergyPerTick);
        __result = 0;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PowerSystem), nameof(PowerSystem.RequestDysonSpherePower))]
    private static void PowerSystem_RequestDysonSpherePower_Postfix(PowerSystem __instance) {
        if (__instance?.planet?.star == null || !MonumentManager.IsMonumentStar(__instance.planet.star.id)) { return; }
        Vector3 sun = __instance.planet.runtimeLocalSunDirection.normalized;
        float increase = (float)((__instance.factory.dysonSphere?.defOrbitRadius ?? 0f) / (__instance.planet.sunDistance * 40000d));
        float eta = 1f - GameMain.history.solarEnergyLossRate;
        for (int id = 1; id < __instance.genCursor; id++) {
            ref PowerGeneratorComponent receiver = ref __instance.genPool[id];
            if (receiver.id != id || !receiver.gamma) { continue; }
            if (receiver.productId == IFE丰碑结晶) {
                receiver.EnergyCap_Gamma_Req(sun.x, sun.y, sun.z, increase, eta);
            } else {
                // 分馏丰碑星系不提供普通戴森电力，直接发电或非结晶模式不输出能量。
                receiver.capacityCurrentTick = 0L;
            }
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PowerSystem), nameof(PowerSystem.RemoveGeneratorComponent))]
    private static void PowerSystem_RemoveGeneratorComponent_Prefix(PowerSystem __instance, int id) {
        if (id <= 0 || id >= __instance.genCursor || !__instance.genPool[id].gamma) { return; }
        lock (Sync) { dirty |= Credits.Remove((__instance.planet.id, __instance.genPool[id].entityId)); }
    }

    internal static double GetRate(int planet, int entity) {
        lock (Sync) { return valid.Contains((planet, entity)) ? share * 3600d : 0d; }
    }
    internal static bool TakeDirty() { lock (Sync) { bool result = dirty; dirty = false; return result; } }

    internal static void Export(BinaryWriter writer) {
        lock (Sync) {
            writer.WriteBlocks(
                ("Credits", w => w.WriteList(Credits.OrderBy(pair => pair.Key.Planet).ThenBy(pair => pair.Key.Entity).ToArray(), (item, pair) => {
                    item.WriteBlocks(
                        ("Identity", field => { field.Write(pair.Key.Planet); field.Write(pair.Key.Entity); }),
                        ("Fraction", field => field.Write(pair.Value.Fraction))
                    );
                })),
                ("Share", w => w.Write(share)),
                ("Receivers", ExportReceivers)
            );
        }
    }

    private static void ExportReceivers(BinaryWriter writer) {
        var receivers = new List<(int Planet, int Entity, float Count, bool Active)>();
        GameData data = GameMain.data;
        for (int f = 0; data != null && f < data.factoryCount; f++) {
            PlanetFactory factory = data.factories[f];
            if (factory?.powerSystem == null) { continue; }
            for (int id = 1; id < factory.powerSystem.genCursor; id++) {
                ref PowerGeneratorComponent receiver = ref factory.powerSystem.genPool[id];
                if (receiver.id == id && receiver.gamma && receiver.productId == IFE丰碑结晶) {
                    receivers.Add((factory.planetId, receiver.entityId, receiver.productCount, valid.Contains((factory.planetId, receiver.entityId))));
                }
            }
        }
        writer.WriteList(receivers, (item, receiver) => item.WriteBlocks(
            ("Identity", field => { field.Write(receiver.Planet); field.Write(receiver.Entity); }),
            ("Count", field => field.Write(receiver.Count)),
            ("Active", field => field.Write(receiver.Active))
        ));
    }

    internal static void Import(BinaryReader reader) {
        IntoOtherSave();
        lock (Sync) {
            reader.ReadBlocks(
                ("Credits", r => r.ReadList(item => {
                    (int Planet, int Entity) key = default; double fraction = 0d;
                    item.ReadBlocks(
                        ("Identity", field => key = (field.ReadInt32(), field.ReadInt32())),
                        ("Fraction", field => fraction = field.ReadDouble())
                    );
                    if (key.Planet <= 0 || key.Entity <= 0 || !(fraction >= 0d && fraction < 1d) || Credits.ContainsKey(key)) {
                        throw new InvalidDataException("丰碑接收余量无效。");
                    }
                    Credits.Add(key, new Credit { Fraction = fraction });
                })),
                ("Share", r => {
                    double value = r.ReadDouble();
                    if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d) { throw new InvalidDataException("丰碑接收速率无效。"); }
                    share = value;
                }),
                ("Receivers", r => r.ReadList(item => {
                    (int Planet, int Entity) key = default; float amount = 0f; bool active = false;
                    item.ReadBlocks(
                        ("Identity", field => key = (field.ReadInt32(), field.ReadInt32())),
                        ("Count", field => amount = field.ReadSingle()),
                        ("Active", field => active = field.ReadBoolean())
                    );
                    if (key.Planet <= 0 || key.Entity <= 0 || !(amount >= 0f && amount <= 20f)) { throw new InvalidDataException("丰碑接收库存无效。"); }
                    if (active) { valid.Add(key); }
                    if (!NebulaMultiplayerModAPI.IsClient) { return; }
                    PlanetFactory factory = GameMain.galaxy?.PlanetById(key.Planet)?.factory;
                    if (factory?.powerSystem == null || key.Entity >= factory.entityCursor || factory.entityPool[key.Entity].id != key.Entity) { return; }
                    int id = factory.entityPool[key.Entity].powerGenId;
                    if (id <= 0 || id >= factory.powerSystem.genCursor || !factory.powerSystem.genPool[id].gamma) { return; }
                    factory.powerSystem.genPool[id].productId = IFE丰碑结晶;
                    factory.powerSystem.genPool[id].productCount = amount;
                }))
            );
        }
        FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
    }

    internal static void ImportLegacy(BinaryReader reader) {
        if (reader.ReadInt32() != 1) { throw new InvalidDataException("不支持的丰碑接收格式。"); }
        int count = reader.ReadInt32();
        if (count < 0 || count > 1000000) { throw new InvalidDataException("丰碑接收数量越界。"); }
        Dictionary<(int Planet, int Entity), Credit> restored = [];
        for (int i = 0; i < count; i++) {
            int planet = reader.ReadInt32(), entity = reader.ReadInt32(); double fraction = reader.ReadDouble();
            if (planet <= 0 || entity <= 0 || !(fraction >= 0d && fraction < 1d) || restored.ContainsKey((planet, entity))) {
                throw new InvalidDataException("丰碑接收余量无效。");
            }
            restored.Add((planet, entity), new Credit { Fraction = fraction });
        }
        double restoredShare = reader.ReadDouble();
        int receiverCount = reader.ReadInt32();
        if (double.IsNaN(restoredShare) || double.IsInfinity(restoredShare) || restoredShare < 0d || receiverCount < 0 || receiverCount > 1000000) {
            throw new InvalidDataException("丰碑接收快照无效。");
        }
        var receivers = new Dictionary<(int Planet, int Entity), (float Count, bool Active)>();
        for (int i = 0; i < receiverCount; i++) {
            var key = (reader.ReadInt32(), reader.ReadInt32());
            float amount = reader.ReadSingle(); bool active = reader.ReadBoolean();
            if (key.Item1 <= 0 || key.Item2 <= 0 || !(amount >= 0f && amount <= 20f) || receivers.ContainsKey(key)) {
                throw new InvalidDataException("丰碑接收库存无效。");
            }
            receivers.Add(key, (amount, active));
        }
        if (NebulaMultiplayerModAPI.IsClient) {
            foreach (var pair in receivers) {
                PlanetFactory factory = GameMain.galaxy?.PlanetById(pair.Key.Planet)?.factory;
                int entity = pair.Key.Entity;
                if (factory == null || entity >= factory.entityCursor || factory.entityPool[entity].id != entity) { continue; }
                int id = factory.entityPool[entity].powerGenId;
                if (id <= 0 || id >= factory.powerSystem.genCursor || !factory.powerSystem.genPool[id].gamma) { continue; }
                factory.powerSystem.genPool[id].productId = IFE丰碑结晶;
                factory.powerSystem.genPool[id].productCount = pair.Value.Count;
            }
        }
        lock (Sync) {
            Credits.Clear(); foreach (var pair in restored) { Credits.Add(pair.Key, pair.Value); }
            valid = receivers.Where(pair => pair.Value.Active).Select(pair => pair.Key).ToHashSet();
            share = restoredShare; dirty = false;
            FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
        }
    }

    internal static void IntoOtherSave() {
        lock (Sync) { Credits.Clear(); valid.Clear(); share = 0d; dirty = false; }
        FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
        needsReceiverCleanup = true;
    }
}
