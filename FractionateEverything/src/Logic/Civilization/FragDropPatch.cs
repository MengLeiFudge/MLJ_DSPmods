using System;
using System.Collections.Generic;
using System.Reflection;
using FE.Compatibility.Nebula;
using HarmonyLib;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>
/// 黑雾击杀的 Frag 与通用原胚掉落入口。无黑雾存档仍由探索资源点提供原胚和完整主线。
/// </summary>
public static class FragDropPatch {
    private const int DropProbabilityScale = 10000;
    private const int DropLifetime = 1800;
    private const double BaseFragDropProbability = 0.10d;
    private const double EmbryoDropProbability = 0.01d;
    // 0.10.35.29642 起由原版方法统一处理全局过滤与行星覆盖。
    private static readonly Func<TrashSystem, int, int, bool> QueryEnemyDropBan =
        AccessTools.Method(typeof(TrashSystem), "IsEnemyDropBanned", [typeof(int), typeof(int)])
            ?.CreateDelegate(typeof(Func<TrashSystem, int, int, bool>)) as Func<TrashSystem, int, int, bool>;
    private static readonly FieldInfo LegacyDropBansField = QueryEnemyDropBan == null
        ? AccessTools.Field(typeof(TrashSystem), "enemyDropBans")
        : null;

    /// <summary>
    /// 每次黑雾击杀分别按固定概率判定 Frag 与通用原胚。
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameHistoryData), nameof(GameHistoryData.OnEnemyKilled))]
    private static void GameHistoryData_OnEnemyKilled_Postfix(GameHistoryData __instance,
        ref EnemyData enemyData) {
        TrashSystem trashSystem = __instance?.gameData?.trashSystem;
        if (NebulaMultiplayerModAPI.IsClient || enemyData.id <= 0 || trashSystem == null) {
            return;
        }

        ExplorationChallengeFacts.RecordKill(ref enemyData);
        TryDropItem(__instance.gameData, trashSystem, ref enemyData, IFE残片, BaseFragDropProbability);
        if (ExplorationManager.HasProducedFirstMatrix()) {
            TryDropItem(__instance.gameData, trashSystem, ref enemyData, IFE通用原胚,
                EmbryoDropProbability);
        }
    }

    private static void TryDropItem(GameData gameData, TrashSystem trashSystem, ref EnemyData enemyData,
        int itemId, double probability) {
        int planetId = enemyData.isSpace ? 0 : enemyData.astroId;
        bool banned = QueryEnemyDropBan != null
            ? QueryEnemyDropBan(trashSystem, planetId, itemId)
            : (LegacyDropBansField?.GetValue(trashSystem) as ISet<int>)?.Contains(itemId) == true;
        if (banned) {
            return;
        }
        int threshold = (int)(probability * DropProbabilityScale);
        if (RandomTable.Integer(ref trashSystem.randSeed, DropProbabilityScale) >= threshold) {
            return;
        }

        if (enemyData.isSpace) {
            AddSpaceDrop(gameData, trashSystem, ref enemyData, itemId);
        } else {
            AddGroundDrop(gameData, trashSystem, ref enemyData, itemId);
        }
    }

    private static void AddGroundDrop(GameData gameData, TrashSystem trashSystem, ref EnemyData enemyData,
        int itemId) {
        PlanetFactory[] factories = gameData?.spaceSector?.skillSystem?.astroFactories;
        int astroId = enemyData.astroId;
        if (factories == null || astroId <= 0 || astroId >= factories.Length) {
            return;
        }
        PlanetFactory factory = factories[astroId];
        if (factory != null) {
            trashSystem.AddTrashFromGroundEnemy(itemId, 1, DropLifetime, enemyData.id, factory);
        }
    }

    private static void AddSpaceDrop(GameData gameData, TrashSystem trashSystem, ref EnemyData enemyData,
        int itemId) {
        SpaceSector sector = gameData?.spaceSector;
        EnemyDFHiveSystem hive = sector?.GetHiveByAstroId(enemyData.originAstroId);
        StarData star = hive?.starData;
        if (sector == null || star == null || !enemyData.positionIsValid) {
            return;
        }

        VectorLF3 localPosition = enemyData.pos;
        Quaternion localRotation = enemyData.rot;
        Vector3 localVelocity = enemyData.vel;
        sector.TransformFromAstro_ref(enemyData.astroId, out VectorLF3 universalPosition,
            out Quaternion universalRotation, ref localPosition, ref localRotation);
        sector.TransformVelocityFromAstro_ref(enemyData.astroId, out Vector3 universalVelocity,
            ref localPosition, ref localVelocity);

        TrashData trashData = new() {
            warningId = 0,
            landPlanetId = 0,
            nearPlanetId = 0,
            nearStarId = star.astroId,
            nearStarGravity = trashSystem.GetStarGravity(star.id),
            life = DropLifetime,
            lPos = Vector3.zero,
            lRot = Quaternion.identity,
            uPos = universalPosition + RandomTable.SphericNormal(ref trashSystem.randSeed, 0.2),
            uRot = universalRotation,
            uVel = universalVelocity + (Vector3)RandomTable.SphericNormal(ref trashSystem.randSeed, 1.5),
            uAgl = RandomTable.SphericNormal(ref trashSystem.randSeed, 0.03),
        };
        TrashObject trashObject = new(itemId, 1, 0,
            Maths.QInvRotateLF(gameData.relativeRot, trashData.uPos - gameData.relativePos),
            Quaternion.Inverse(gameData.relativeRot) * trashData.uRot);
        trashSystem.container.NewTrash(trashObject, trashData);
    }
}
