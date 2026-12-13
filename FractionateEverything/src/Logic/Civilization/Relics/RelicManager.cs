using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NebulaAPI;
using UnityEngine;

using FE.Compatibility.Nebula;

using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Relics;

/// <summary>当前星图的遗物点和主机持有的发现、收集账本。</summary>
public static class RelicManager {
    private const float PlacementHeight = 7.5f;
    private const float HomeClearance = 200f;
    private const double DiscoveryDistanceSquared = 240d * 240d;
    private const double ClaimDistanceSquared = 30d * 30d + PlacementHeight * PlacementHeight;
    private static readonly object Sync = new();
    private static readonly HashSet<string> CollectedRelics = new(StringComparer.Ordinal);
    private static readonly HashSet<string> DiscoveredRelics = new(StringComparer.Ordinal);
    private static GalaxyData galaxy;
    private static Site[] sites;
    private static Vector3? homePosition;
    private static long lastHomePlacementSecond = long.MinValue;
    private static bool dirty;

    private readonly struct Site(PlanetData planet, Vector3 localPosition) {
        internal PlanetData Planet { get; } = planet;
        internal int PlanetId => Planet?.id ?? 0;
        internal Vector3 LocalPosition { get; } = localPosition;
        internal bool IsReady => PlanetId > 0 && LocalPosition != Vector3.zero;
        internal VectorLF3 WorldPosition => Planet.uPosition + Maths.QRotateLF(Planet.runtimeRotation, LocalPosition);
    }

    internal readonly struct CollectionEntry(PlanetData planet, bool collected, bool discovered, bool canTrack, bool hasSite) {
        internal PlanetData Planet { get; } = planet;
        internal bool Collected { get; } = collected;
        internal bool Discovered { get; } = discovered;
        internal bool CanTrack { get; } = canTrack;
        internal bool HasSite { get; } = hasSite;
    }

    /// <summary>读取一项陈列状态，只在符合公开条件时提供未收集遗物的标注入口。</summary>
    internal static CollectionEntry GetEntry(RelicDefinition relic) {
        Site site;
        bool collected, discovered;
        lock (Sync) {
            EnsureSites();
            site = sites?[relic.Index] ?? default;
            collected = CollectedRelics.Contains(relic.Id);
            discovered = DiscoveredRelics.Contains(relic.Id);
        }
        bool canTrack = !collected && site.IsReady && ExplorationManager.FirstRelicClaimed
            && (discovered || GrowthTechnologyManager.RelicSurvey || ExplorationManager.HasVisitedRelicStar(site.Planet.star));
        return new CollectionEntry(site.Planet, collected, discovered, canTrack, site.IsReady);
    }

    internal static bool TryGetGuidePosition(RelicDefinition relic, int playerPlanetId, out VectorLF3 position) {
        lock (Sync) {
            EnsureSites();
            Site site = sites?[relic.Index] ?? default;
            if (site.IsReady && !CollectedRelics.Contains(relic.Id)) {
                position = playerPlanetId == site.PlanetId ? site.WorldPosition : site.Planet.uPosition;
                return true;
            }
        }
        position = default;
        return false;
    }

    /// <summary>每秒检查主机已知的玩家位置，发现状态由主机统一登记。</summary>
    internal static void Discover() {
        if (NebulaMultiplayerModAPI.IsClient || !ExplorationManager.FirstRelicClaimed) { return; }
        var players = ChallengeNetwork.GetPlayers();
        bool survey = GrowthTechnologyManager.RelicSurvey;
        lock (Sync) {
            EnsureSites();
            if (sites == null) { return; }
            foreach (RelicDefinition relic in RelicCatalog.All) {
                Site site = sites[relic.Index];
                if (!site.IsReady || DiscoveredRelics.Contains(relic.Id)) { continue; }
                foreach (var player in players) {
                    if (player.Planet != site.PlanetId) { continue; }
                    bool surveyed = survey && Math.Abs((player.Position - site.Planet.uPosition).magnitude - site.Planet.realRadius) <= 70d;
                    if (!surveyed && !IsWithin(site, player.Position, DiscoveryDistanceSquared)) { continue; }
                    DiscoveredRelics.Add(relic.Id);
                    dirty = true;
                    break;
                }
            }
        }
    }

    /// <summary>每十刻检查本机玩家。客户端只发送目录序号，位置由主机独立核验。</summary>
    internal static void CheckClaims() {
        Player player = GameMain.mainPlayer;
        if (!ExplorationManager.FirstRelicClaimed || player?.isAlive != true || player.planetId <= 0) { return; }
        foreach (RelicDefinition relic in RelicCatalog.All) {
            if (NebulaMultiplayerModAPI.IsClient) {
                lock (Sync) {
                    if (!CanClaim(relic, player.uPosition, player.planetId)) { continue; }
                }
                SendClaim(relic.Index);
            } else {
                TryClaimFromClient(relic.Index, player.uPosition, player.planetId);
            }
        }
    }

#if FE_STANDALONE
    private static void SendClaim(int relicIndex) { }
#else
    private static void SendClaim(int relicIndex) => NebulaModAPI.MultiplayerSession?.Network?.SendPacket(
        new CivilizationActionPacket { actionType = 4, markId = relicIndex });
#endif

    /// <summary>仅主机可按已核实的宇宙坐标与星球身份认领；每件遗物只结算一次。</summary>
    public static bool TryClaimFromClient(int relicIndex, VectorLF3 position, int planetId) {
        if (NebulaMultiplayerModAPI.IsClient || !ExplorationManager.FirstRelicClaimed) { return false; }
        RelicDefinition relic = RelicCatalog.Get(relicIndex);
        if (relic == null) { return false; }
        lock (Sync) {
            if (!CanClaim(relic, position, planetId)) { return false; }
            CollectedRelics.Add(relic.Id);
            DiscoveredRelics.Add(relic.Id);
            RelicBonuses.ApplyCollected(CollectedRelics);
            dirty = true;
        }

        var recovery = new ExplorationMark { Kind = ExplorationMarkKind.RelicSouvenir, ItemId = relicIndex, Quality = 1 };
        CivilizationModule.QueueRecoveryPopup(recovery);
        NebulaMultiplayerModAPI.BroadcastExplorationRecovery(recovery);
        return true;
    }

    private static bool CanClaim(RelicDefinition relic, VectorLF3 position, int planetId) {
        if (CollectedRelics.Contains(relic.Id)) { return false; }
        EnsureSites();
        Site site = sites?[relic.Index] ?? default;
        return site.IsReady && site.PlanetId == planetId && IsWithin(site, position, ClaimDistanceSquared);
    }

    private static bool IsWithin(Site site, VectorLF3 position, double distanceSquared) =>
        (position - site.WorldPosition).sqrMagnitude <= distanceSquared;

    internal static bool TakeDirty() {
        lock (Sync) { bool value = dirty; dirty = false; return value; }
    }

    internal static void Export(BinaryWriter writer) {
        lock (Sync) {
            writer.WriteBlocks(
                ("CollectedRelics", w => w.WriteList(CollectedRelics, (item, id) => item.Write(id))),
                ("DiscoveredRelics", w => w.WriteList(DiscoveredRelics, (item, id) => item.Write(id))),
                ("HomePosition", w => {
                    w.Write(homePosition.HasValue);
                    if (homePosition is Vector3 point) {
                        w.Write(point.x); w.Write(point.y); w.Write(point.z);
                    }
                })
            );
        }
    }

    internal static void Import(BinaryReader reader) {
        lock (Sync) {
            CollectedRelics.Clear();
            DiscoveredRelics.Clear();
            homePosition = null;
            reader.ReadBlocks(
                ("CollectedRelics", r => ReadIds(r, CollectedRelics)),
                ("DiscoveredRelics", r => ReadIds(r, DiscoveredRelics)),
                ("HomePosition", r => {
                    if (!r.ReadBoolean()) { return; }
                    var point = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    if (!(point.sqrMagnitude > 0f) || float.IsInfinity(point.sqrMagnitude)) {
                        throw new InvalidDataException("母星遗物坐标无效。");
                    }
                    homePosition = point;
                })
            );
            DiscoveredRelics.UnionWith(CollectedRelics);
            if (sites != null && ReferenceEquals(galaxy, GameMain.galaxy)) {
                sites[1] = new Site(sites[1].Planet, homePosition ?? Vector3.zero);
            }
            dirty = false;
            RelicBonuses.ApplyCollected(CollectedRelics);
        }
    }

    private static void ReadIds(BinaryReader reader, HashSet<string> ids) => reader.ReadList(r => {
        string id = r.ReadString();
        if (RelicCatalog.Contains(id)) { ids.Add(id); }
    }, 1024);

    internal static void AfterImport() {
        lock (Sync) { EnsureSites(); }
    }

    internal static void IntoOtherSave() {
        lock (Sync) {
            galaxy = null;
            sites = null;
            homePosition = null;
            lastHomePlacementSecond = long.MinValue;
            CollectedRelics.Clear();
            DiscoveredRelics.Clear();
            dirty = false;
            RelicBonuses.Reset();
        }
    }

    private static void EnsureSites() {
        GalaxyData current = GameMain.galaxy;
        if (!ReferenceEquals(galaxy, current) || sites == null && current?.stars != null) {
            galaxy = current;
            sites = current?.stars != null ? PlaceSites(current) : null;
            lastHomePlacementSecond = long.MinValue;
        }
        if (sites == null || NebulaMultiplayerModAPI.IsClient || homePosition.HasValue) { return; }
        PlanetData home = sites[1].Planet;
        if (home == null) { return; }
        long second = GameMain.gameTick / 60L;
        if (second == lastHomePlacementSecond) { return; }
        lastHomePlacementSecond = second;
        if (!TryPlaceHome(home, SeedFor(galaxy, home, 1), out Vector3 point)) { return; }
        homePosition = point;
        sites[1] = new Site(home, point);
        dirty = true;
    }

    private static Site[] PlaceSites(GalaxyData current) {
        var result = new Site[RelicCatalog.All.Count + 1];
        var used = new HashSet<int>();
        PlanetData[] planets = current.stars.Where(star => star?.planets != null).SelectMany(star => star.planets)
            .Where(planet => planet?.star != null && planet.id > 0).ToArray();
        PlanetData home = planets.FirstOrDefault(planet => planet.id == current.birthPlanetId);
        PlanetData[] birthRocks = planets.Where(planet => planet.star.id == current.birthStarId
                && planet != home && planet.type != EPlanetType.Gas)
            .OrderBy(planet => planet.index).Take(2).ToArray();

        void Place(RelicDefinition relic, PlanetData planet) {
            if (planet == null) { return; }
            Vector3 point = relic.Id == RelicBonuses.BirthHome ? homePosition ?? Vector3.zero
                : PlaceOnPlanet(planet, SeedFor(current, planet, relic.Index));
            result[relic.Index] = new Site(planet, point);
            used.Add(planet.id);
        }

        foreach (RelicDefinition relic in RelicCatalog.All.Where(relic => relic.Group == RelicGroup.BirthSystem)) {
            PlanetData planet = relic.Id switch {
                RelicBonuses.BirthHome => home,
                RelicBonuses.BirthRock2 => birthRocks.ElementAtOrDefault(0),
                RelicBonuses.BirthRock3 => birthRocks.ElementAtOrDefault(1),
                _ => null,
            };
            Place(relic, planet);
        }
        // 先为地貌遗物选择星球，再让适用范围更广的稀有恒星遗物避开已有点位。
        foreach (RelicDefinition relic in RelicCatalog.All.Where(relic => relic.Group != RelicGroup.BirthSystem)
                     .OrderByDescending(relic => relic.Group == RelicGroup.RareTheme)) {
            PlanetData planet = planets.Select(p => (Planet: p, Rank: GetEnvironmentRank(relic.Id, p, current)))
                .Where(candidate => candidate.Rank >= 0)
                .OrderBy(candidate => candidate.Rank)
                .ThenBy(candidate => used.Contains(candidate.Planet.id))
                .ThenBy(candidate => SeedFor(current, candidate.Planet, relic.Index))
                .ThenBy(candidate => candidate.Planet.id)
                .Select(candidate => candidate.Planet).FirstOrDefault();
            Place(relic, planet);
        }
        return result;
    }

    private static int GetEnvironmentRank(string id, PlanetData planet, GalaxyData current) {
        StarData star = planet.star;
        int rockRank = planet.type == EPlanetType.Gas ? 1 : 0;
        int birthStarRank = star.id == current.birthStarId ? 1 : 0;
        return id switch {
            RelicBonuses.StarBlackHole when star.type == EStarType.BlackHole => rockRank,
            RelicBonuses.StarNeutron when star.type == EStarType.NeutronStar => rockRank,
            RelicBonuses.StarWhiteDwarf when star.type == EStarType.WhiteDwarf => rockRank,
            RelicBonuses.StarRedGiant when star.type == EStarType.GiantStar && star.spectr <= ESpectrType.K => rockRank,
            RelicBonuses.StarBlueGiant when star.type == EStarType.GiantStar && (star.spectr is ESpectrType.B or ESpectrType.O) => rockRank,
            RelicBonuses.StarOType when star.type == EStarType.MainSeqStar && star.spectr == ESpectrType.O => rockRank,
            RelicBonuses.ThemeOcean when planet.id != current.birthPlanetId && planet.type != EPlanetType.Gas
                && planet.theme is 16 or 18 => 0,
            RelicBonuses.ThemeOcean when planet.id != current.birthPlanetId && planet.type == EPlanetType.Ocean => 1,
            RelicBonuses.ThemeLava when planet.type == EPlanetType.Vocano => birthStarRank,
            RelicBonuses.ThemeIce when planet.type == EPlanetType.Ice => birthStarRank,
            _ => -1,
        };
    }

    private static uint SeedFor(GalaxyData current, PlanetData planet, int relicIndex) {
        uint seed = unchecked((uint)current.seed * 16777619u ^ (uint)(planet?.id ?? 0) * 2246822519u
            ^ (uint)(planet?.seed ?? 0) * 3266489917u ^ (uint)relicIndex * 374761393u);
        GetRandDouble(ref seed);
        return seed;
    }

    private static Vector3 PlaceOnPlanet(PlanetData planet, uint seed) {
        double y = 2d * GetRandDouble(ref seed) - 1d;
        double angle = 2d * Math.PI * GetRandDouble(ref seed);
        return SphereDirection(y, angle) * (planet.realRadius + PlacementHeight);
    }

    /// <summary>母星按固定顺序选点。首次通过主机的基地安全检查后，随存档和快照保留该坐标。</summary>
    private static bool TryPlaceHome(PlanetData planet, uint seed, out Vector3 point) {
        point = default;
        PlanetFactory factory = planet?.factory;
        var bases = factory?.enemySystem?.bases;
        if (bases == null || factory.enemyPool == null || planet.birthPoint.sqrMagnitude < 1f
            || planet.realRadius * Mathf.PI < HomeClearance) { return false; }

        var excluded = new List<Vector3> { planet.birthPoint.normalized };
        for (int i = 1; i < bases.cursor; i++) {
            DFGBaseComponent b = bases[i];
            if (b == null || b.id != i || b.enemyId <= 0 || b.enemyId >= factory.enemyPool.Length) { continue; }
            ref EnemyData enemy = ref factory.enemyPool[b.enemyId];
            if (enemy.id == b.enemyId) { excluded.Add(((Vector3)enemy.pos).normalized); }
        }
        float clearanceDot = Mathf.Cos(HomeClearance / planet.realRadius);
        double phase = 2d * Math.PI * GetRandDouble(ref seed);
        const int samples = 1024;
        int start = (int)(GetRandDouble(ref seed) * samples);
        for (int i = 0; i < samples; i++) {
            int sample = (start + i) % samples;
            Vector3 direction = SphereDirection(2d * (sample + 0.5d) / samples - 1d, phase + sample * 2.399963229728653d);
            if (excluded.Any(zone => Vector3.Dot(zone, direction) > clearanceDot)) { continue; }
            point = direction * (planet.realRadius + PlacementHeight);
            return true;
        }
        return false;
    }

    private static Vector3 SphereDirection(double y, double angle) {
        double ring = Math.Sqrt(1d - y * y);
        return new Vector3((float)(ring * Math.Cos(angle)), (float)y, (float)(ring * Math.Sin(angle)));
    }
}
