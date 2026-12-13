using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FE.Compatibility.Nebula;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>重要广播的任务类型；路线始终可作为现场替代方案。</summary>
public enum SignalChallengeKind { Route = 1, Combat = 2, Production = 3, Analysis = 4, Nutrition = 5 }

/// <summary>挑战的持久事实；归探索锁保护，不直接暴露给窗口或工厂线程。</summary>
internal sealed class SignalChallenge {
    public int MarkId;
    public SignalChallengeKind Kind;
    public int Reward;
    public bool Started;
    public long StartTick;
    public int Owner = -1;
    public int Progress;
    public int Required;
    public int RecipeId;
    public int RequiredMachines;
    public int QualifiedMachines;
    public long OutsideSince;
    public Vector3[] Route = [];
    /// <summary>工厂任务启动时的累计事实基准，避免历史产量直接完成新任务。</summary>
    public long Baseline;
    /// <summary>参与任务的既有或新建设备，实体身份防止拆除重用组件号冒领。</summary>
    public readonly Dictionary<int, (int Entity, int Produced)> Machines = [];
    public long LastMachineScanSecond = long.MinValue;
    public PlanetFactory MachineFactory;
    public int[] ProductRegister;
}

/// <summary>交给页面的挑战副本，可独立使用航迹数组。</summary>
public sealed class SignalChallengeView {
    public int MarkId { get; internal set; }
    public SignalChallengeKind Kind { get; internal set; }
    public bool Started { get; internal set; }
    public int Progress { get; internal set; }
    public int Required { get; internal set; }
    public int Reward { get; internal set; }
    public int RecipeId { get; internal set; }
    public int Machines { get; internal set; }
    public int RequiredMachines { get; internal set; }
    public Vector3[] Route { get; internal set; }
}

public static partial class ExplorationManager {
    private static readonly Dictionary<int, SignalChallenge> Challenges = [];
    private static int activeChallengeCount;
    private static bool challengeTargetsDirty;
    private static bool challengeTargetsPublished;
    private static readonly List<SignalChallenge> ChallengeTickBuffer = new(2);
    private static readonly List<int> RemovedMachines = [];
    internal static bool HasActiveChallenges => Volatile.Read(ref activeChallengeCount) > 0;
    private static bool hasRouteChallenges;
    internal static bool HasRouteChallenges => Volatile.Read(ref hasRouteChallenges);

    private static void SyncActiveChallengeCountUnsafe() {
        bool hasRoute = false;
        foreach (SignalChallenge challenge in Challenges.Values) {
            if (challenge.Kind == SignalChallengeKind.Route) { hasRoute = true; break; }
        }
        Volatile.Write(ref activeChallengeCount, Challenges.Count);
        Volatile.Write(ref hasRouteChallenges, hasRoute);
    }

    /// <summary>交给页面和HUD的只读摘要；航迹数组另行读取，避免每帧复制点位。</summary>
    internal readonly struct Summary(int markId, SignalChallengeKind kind, bool started, int progress, int required,
        int reward, int recipeId, int machines, int requiredMachines) {
        public readonly int MarkId = markId;
        public readonly SignalChallengeKind Kind = kind;
        public readonly bool Started = started;
        public readonly int Progress = progress;
        public readonly int Required = required;
        public readonly int Reward = reward;
        public readonly int RecipeId = recipeId;
        public readonly int Machines = machines;
        public readonly int RequiredMachines = requiredMachines;
    }

    /// <summary>唯一移除入口：移除后同步活动数量，避免UI继续读取已取消任务。</summary>
    private static void RemoveChallengeUnsafe(int id) {
        if (!Challenges.Remove(id)) { return; }
        challengeTargetsDirty = true;
        SyncActiveChallengeCountUnsafe();
        MarkDirty();
    }

    /// <summary>挑战整体替换或切档后丢弃旧工厂目标与待处理事实，并按当前字典重建目标。</summary>
    private static void ResetChallengeTargetsUnsafe() {
        ExplorationChallengeFacts.Clear();
        SyncActiveChallengeCountUnsafe();
        challengeTargetsPublished = false;
        challengeTargetsDirty = !NebulaMultiplayerModAPI.IsClient && HasActiveChallenges;
        ChallengeTickBuffer.Clear();
    }

    private const float RouteWidth = 18f;
    private const float ChallengeWorkRadius = 120f;

    /// <summary>仅高质量广播占用挑战名额，其他类型地点使用各自结算规则。</summary>
    private static void TryCreateChallenge(ExplorationMark mark) {
        if (mark.Quality < 2 || Challenges.Count >= 2) { return; }
        PlanetData planet = GameMain.galaxy.PlanetById(mark.PlanetId);
        var challenge = new SignalChallenge {
            MarkId = mark.Id, Kind = (SignalChallengeKind)(1 + NextInt(5)),
            Reward = ResearchManager.GetChallengeMemoryReward(ResearchManager.CurrentMatrixStage, mark.Quality),
            RequiredMachines = 1,
        };
        if (planet.type == EPlanetType.Gas) { challenge.Kind = SignalChallengeKind.Route; }
        if (challenge.Kind == SignalChallengeKind.Combat) {
            PlanetFactory factory = planet.factory;
            int enemy = 0;
            if (factory?.enemyPool != null) {
                for (int i = 1; i < factory.enemyCursor; i++) {
                    if (factory.enemyPool[i].id == i && factory.enemyPool[i].dfGBaseId > 0) { enemy = i; break; }
                }
            }
            if (enemy == 0) { challenge.Kind = SignalChallengeKind.Route; }
            else {
                Vector3 direction = ((Vector3)factory.enemyPool[enemy].pos).normalized;
                Vector3 axis = Vector3.Cross(direction, Mathf.Abs(direction.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                mark.LocalPosition = Quaternion.AngleAxis(80f / planet.realRadius * Mathf.Rad2Deg, axis) * direction * MarkRadius(planet);
                challenge.Required = mark.Quality == 3 ? 24 : 12;
            }
        }
        if (challenge.Kind == SignalChallengeKind.Production && !ConfigureProductionChallenge(mark, challenge)) {
            challenge.Kind = SignalChallengeKind.Route;
        }
        if (challenge.Kind is SignalChallengeKind.Analysis or SignalChallengeKind.Nutrition) {
            challenge.Required = challenge.Kind == SignalChallengeKind.Analysis ? 64 : 32;
        }
        if (challenge.Kind == SignalChallengeKind.Route) { MakeRoute(mark, challenge); }
        Challenges.Add(mark.Id, challenge);
        SyncActiveChallengeCountUnsafe();
        MarkDirty();
    }

    private static readonly (int MinimumStage, int[] Items, int RequiredQuality2, int RequiredQuality3)[] ProductionTiers = [
        (5, [I量子芯片, I引力透镜, I位面过滤器, I处理器], 60, 100),
        (3, [I处理器, I微晶元件, I粒子容器], 120, 180),
        (int.MinValue, [I电路板, I磁线圈, I齿轮], 240, 360),
    ];

    /// <summary>在当前阶段可用的最高一档中等概率选择已解锁的制造配方。</summary>
    private static bool ConfigureProductionChallenge(ExplorationMark mark, SignalChallenge challenge) {
        int stage = ResearchManager.CurrentMatrixStage;
        foreach (var tier in ProductionTiers) {
            if (stage < tier.MinimumStage) { continue; }
            RecipeProto[] candidates = tier.Items.Select(id => LDB.items.Select(id)?.maincraft)
                .Where(recipe => recipe != null && recipe.Type == ERecipeType.Assemble && GameMain.history.RecipeUnlocked(recipe.ID))
                .Distinct().ToArray();
            if (candidates.Length == 0) { continue; }
            challenge.RecipeId = candidates[NextInt(candidates.Length)].ID;
            challenge.Required = mark.Quality == 3 ? tier.RequiredQuality3 : tier.RequiredQuality2;
            return true;
        }
        return false;
    }

    /// <summary>按真实半径限制航迹总长；固定折线路径不会随玩家移动重生成。</summary>
    private static void MakeRoute(ExplorationMark mark, SignalChallenge challenge) {
        PlanetData planet = GameMain.galaxy.PlanetById(mark.PlanetId);
        int segments = 3;
        float length = Mathf.Min(120f, 0.5f * Mathf.PI * planet.realRadius);
        challenge.Route = new Vector3[segments + 1];
        challenge.Route[0] = mark.LocalPosition.normalized * MarkRadius(planet);
        Vector3 normal = challenge.Route[0].normalized;
        Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        for (int i = 1; i <= segments; i++) {
            Vector3 direction = challenge.Route[i - 1].normalized;
            tangent = Vector3.ProjectOnPlane(tangent, direction).normalized;
            tangent = Quaternion.AngleAxis(i % 2 == 0 ? -35f : 35f, direction) * tangent;
            Vector3 axis = Vector3.Cross(direction, tangent).normalized;
            challenge.Route[i] = Quaternion.AngleAxis(length / segments / planet.realRadius * Mathf.Rad2Deg, axis) * direction * MarkRadius(planet);
        }
        challenge.Required = segments;
    }

    public static SignalChallengeView GetChallenge(int markId) {
        if (!HasActiveChallenges) { return null; }
        lock (Sync) {
            if (!Challenges.TryGetValue(markId, out SignalChallenge c)) { return null; }
            return new SignalChallengeView {
                MarkId = markId, Kind = c.Kind, Started = c.Started, Progress = c.Progress, Required = c.Required,
                Reward = FindMark(markId) is ExplorationMark mark ? GetMemoryReward(mark) : c.Reward,
                RecipeId = c.RecipeId, RequiredMachines = c.RequiredMachines, Machines = c.QualifiedMachines,
                Route = (Vector3[])c.Route.Clone(),
            };
        }
    }

    /// <summary>读取只读摘要；奖励沿预览与结算共用的固定基础值，缺少任务时返回 false。</summary>
    internal static bool TryGetChallengeSummary(int markId, out Summary summary) {
        if (!HasActiveChallenges) { summary = default; return false; }
        lock (Sync) {
            if (!Challenges.TryGetValue(markId, out SignalChallenge c)) { summary = default; return false; }
            summary = new(markId, c.Kind, c.Started, c.Progress, c.Required,
                FindMark(markId) is ExplorationMark mark ? GetMemoryReward(mark) : c.Reward,
                c.RecipeId, c.QualifiedMachines, c.RequiredMachines);
            return true;
        }
    }

    /// <summary>航迹点位写入后数组引用固定，UI只读；不是航迹任务时不返回路线。</summary>
    internal static bool TryGetChallengeRoute(int markId, out Vector3[] route, out int progress) {
        if (!HasActiveChallenges) { route = []; progress = 0; return false; }
        lock (Sync) {
            if (Challenges.TryGetValue(markId, out SignalChallenge c) && c.Kind == SignalChallengeKind.Route && c.Route.Length > 1) {
                route = c.Route; progress = c.Progress; return true;
            }
            route = []; progress = 0; return false;
        }
    }

    /// <summary>指引当前应抵达的航迹节点；未开始时指向起点，进行中指向下一节点。</summary>
    internal static bool TryGetChallengeRoutePoint(int markId, out Vector3 point) {
        if (!HasActiveChallenges) { point = default; return false; }
        lock (Sync) {
            if (Challenges.TryGetValue(markId, out SignalChallenge c) && c.Kind == SignalChallengeKind.Route && c.Route.Length > 1) {
                point = c.Route[Mathf.Clamp(c.Started ? c.Progress + 1 : 0, 0, c.Route.Length - 1)]; return true;
            }
            point = default; return false;
        }
    }

    /// <summary>显示合格事实；不是仓储物品提交，也不采用全局历史产量。</summary>
    public static string GetChallengeDescription(int markId) {
        if (!TryGetChallengeSummary(markId, out Summary c)) { return ""; }
        string progress = string.Format("FE.Challenge.Progress".Translate(), c.Progress, c.Required, c.Reward);
        string rules = c.Kind switch {
            SignalChallengeKind.Route => "FE.Challenge.Route".Translate(),
            SignalChallengeKind.Combat => "FE.Challenge.Combat".Translate(),
            SignalChallengeKind.Analysis => "FE.Challenge.Analysis".Translate(),
            SignalChallengeKind.Nutrition => "FE.Challenge.Nutrition".Translate(),
            _ => string.Format("FE.Challenge.Production".Translate(), LDB.recipes.Select(c.RecipeId)?.name,
                c.RequiredMachines, c.Machines),
        };
        return "\n\n" + rules + "\n" + progress + (c.Started ? "" : "\n" + "FE.Challenge.Dormant".Translate());
    }

    /// <summary>本地页面仅在真实抵达时提供替代操作，主机仍会独立复核。</summary>
    public static bool CanSwitchChallenge(int markId) {
        lock (Sync) {
            Player player = GameMain.mainPlayer;
            ExplorationMark mark = FindMark(markId);
            return player?.isAlive == true && mark != null && Challenges.TryGetValue(markId, out SignalChallenge c)
                && c.Kind != SignalChallengeKind.Route && IsWithinArrival(mark, player.uPosition, player.planetId);
        }
    }

    /// <summary>在已发现地点现场切换路线，清除原挑战的产量、击杀和参与者，不远程推进。</summary>
    public static void SwitchChallengeToRoute(int markId, VectorLF3 position, int planetId) {
        if (NebulaMultiplayerModAPI.IsClient) { return; }
        lock (Sync) {
            if (!Challenges.TryGetValue(markId, out SignalChallenge c) || c.Kind == SignalChallengeKind.Route) { return; }
            ExplorationMark mark = FindMark(markId);
            if (mark == null || !DiscoveredMarks.ContainsKey(markId) || !IsWithinArrival(mark, position, planetId)) { return; }
            c.Kind = SignalChallengeKind.Route; c.Started = false; c.Progress = 0; c.Owner = -1; c.OutsideSince = 0; c.Machines.Clear();
            MakeRoute(mark, c);
            SyncActiveChallengeCountUnsafe();
            challengeTargetsDirty = true;
            MarkDirty();
        }
    }

    /// <summary>主线程读取已验证的玩家位置；同一路线只接受一名参与者连续完成。</summary>
    private static void TickChallenges(long tick) {
        if (Challenges.Count == 0) {
            if (challengeTargetsPublished || challengeTargetsDirty) { ResetChallengeTargetsUnsafe(); }
            return;
        }
        var players = ChallengeNetwork.GetPlayers();
        long second = tick / 60L;
        ChallengeTickBuffer.Clear();
        ChallengeTickBuffer.AddRange(Challenges.Values);
        foreach (SignalChallenge c in ChallengeTickBuffer) {
            ExplorationMark mark = FindMark(c.MarkId);
            if (mark == null) { RemoveChallengeUnsafe(c.MarkId); continue; }
            PlanetData planet = GameMain.galaxy.PlanetById(mark.PlanetId);
            if (planet == null) { continue; }
            if (!c.Started) {
                foreach (var player in players) {
                    if (!IsWithinArrival(mark, player.Position, player.Planet)) { continue; }
                    c.Started = true; c.StartTick = tick; c.Owner = player.Id; c.OutsideSince = 0;
                    c.Baseline = AbilityTasks.Count(c.Kind == SignalChallengeKind.Analysis ? "Analysis" : "Digestion");
                    challengeTargetsDirty |= c.Kind is SignalChallengeKind.Combat or SignalChallengeKind.Production;
                    MarkDirty(); break;
                }
            }
            if (c.Started && c.Kind is SignalChallengeKind.Analysis or SignalChallengeKind.Nutrition) {
                long current = AbilityTasks.Count(c.Kind == SignalChallengeKind.Analysis ? "Analysis" : "Digestion");
                int progress = (int)Math.Min(c.Required, Math.Max(0, current - c.Baseline));
                if (progress != c.Progress) { c.Progress = progress; MarkDirty(); }
                if (progress >= c.Required) { CompleteChallenge(mark, c); }
                continue;
            }
            if (c.Started && c.Kind == SignalChallengeKind.Production) {
                if (c.LastMachineScanSecond != second || !ReferenceEquals(c.MachineFactory, planet.factory)) {
                    c.LastMachineScanSecond = second;
                    RegisterExistingMachines(c, planet.factory);
                }
                int qualified = CountWorkingMachines(c);
                if (qualified != c.QualifiedMachines) { c.QualifiedMachines = qualified; MarkDirty(); }
                if (c.Progress >= c.Required && qualified >= c.RequiredMachines) { CompleteChallenge(mark, c); }
            }
            if (!c.Started || c.Kind != SignalChallengeKind.Route) { continue; }
            bool inPlanet = false;
            Vector3 local = Vector3.zero;
            foreach (var player in players) {
                if (player.Id != c.Owner) { continue; }
                inPlanet = player.Planet == mark.PlanetId;
                if (inPlanet) { local = (Vector3)Maths.QRotateLF(Quaternion.Inverse(planet.runtimeRotation), player.Position - planet.uPosition); }
                break;
            }
            Vector3 point = local.normalized * MarkRadius(planet);
            Vector3 start = c.Route[c.Progress], end = c.Route[c.Progress + 1];
            Vector3 segment = end - start;
            float t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / segment.sqrMagnitude);
            float deviation = Vector3.Distance(point, Vector3.Lerp(start, end, t).normalized * MarkRadius(planet));
            if (!inPlanet || Mathf.Abs(local.magnitude - planet.realRadius) > 70f || deviation > RouteWidth) {
                if (c.OutsideSince == 0) { c.OutsideSince = tick; }
                if (tick - c.OutsideSince >= 180) {
                    c.Started = false; c.Progress = 0; c.Owner = -1; c.OutsideSince = 0; MarkDirty();
                }
                continue;
            }
            c.OutsideSince = 0;
            if (Vector3.Distance(point, end) <= RouteWidth) {
                c.Progress++; MarkDirty();
                if (c.Progress == c.Required) { CompleteChallenge(mark, c); }
            }
        }
        DrainChallengeFacts();
        ChallengeTickBuffer.Clear();
        if (challengeTargetsDirty) { SyncChallengeTargetsUnsafe(); }
    }

    /// <summary>按当前已开启任务重建工厂线程目标；被替换的挑战在下一刻自动恢复。</summary>
    private static void SyncChallengeTargetsUnsafe() {
        challengeTargetsDirty = false;
        challengeTargetsPublished = Challenges.Count > 0;
        ExplorationChallengeFacts.SetTargets(Challenges.Values.Where(c => c.Started && c.Kind == SignalChallengeKind.Production)
            .Select(c => (FindMark(c.MarkId)?.PlanetId ?? 0, c.RecipeId,
                c.Machines.Select(m => (m.Key, m.Value.Entity)).ToArray())).ToArray(),
            Challenges.Values.Any(c => c.Started && c.Kind == SignalChallengeKind.Combat));
    }

    private static int CountWorkingMachines(SignalChallenge challenge) {
        PlanetFactory factory = GameMain.galaxy?.PlanetById(FindMark(challenge.MarkId)?.PlanetId ?? 0)?.factory;
        if (factory?.factorySystem == null) { return 0; }
        AssemblerComponent[] pool = factory.factorySystem.assemblerPool;
        return challenge.Machines.Count(pair => pair.Value.Produced > 0 && pair.Key > 0 && pair.Key < pool.Length
            && pool[pair.Key].id == pair.Key && pool[pair.Key].entityId == pair.Value.Entity && pool[pair.Key].recipeId == challenge.RecipeId);
    }

    private static void CompleteChallenge(ExplorationMark mark, SignalChallenge challenge) {
        mark.ItemId = IFE记忆源点; mark.Count = GetMemoryReward(mark);
        // 移除挑战后才进入常规认领，固定奖励不再经过普通点随机表。
        RemoveChallengeUnsafe(mark.Id);
        Claim(mark);
    }

    /// <summary>将既有和新建设备纳入任务，只累计任务开始后的实际产出。</summary>
    private static void RegisterExistingMachines(SignalChallenge challenge, PlanetFactory factory) {
        var statistics = GameMain.statistics?.production?.factoryStatPool;
        int[] register = factory != null && statistics != null && (uint)factory.index < (uint)statistics.Length
            ? statistics[factory.index]?.productRegister : null;
        challengeTargetsDirty |= !ReferenceEquals(challenge.ProductRegister, register)
            || !ReferenceEquals(challenge.MachineFactory, factory);
        challenge.ProductRegister = register;
        challenge.MachineFactory = factory;
        if (factory?.factorySystem == null) { return; }
        var system = factory.factorySystem;
        RemovedMachines.Clear();
        foreach (var machine in challenge.Machines) {
            if (machine.Key <= 0 || machine.Key >= system.assemblerCursor
                || system.assemblerPool[machine.Key].id != machine.Key
                || system.assemblerPool[machine.Key].entityId != machine.Value.Entity) {
                RemovedMachines.Add(machine.Key);
            }
        }
        foreach (int id in RemovedMachines) { challenge.Machines.Remove(id); }
        if (RemovedMachines.Count > 0) { challengeTargetsDirty = true; MarkDirty(); }
        for (int id = 1; id < system.assemblerCursor; id++) {
            ref AssemblerComponent machine = ref system.assemblerPool[id];
            if (machine.id != id || machine.recipeId != challenge.RecipeId) { continue; }
            if (!challenge.Machines.TryGetValue(id, out var tracked) || tracked.Entity != machine.entityId) {
                challenge.Machines[id] = (machine.entityId, 0); challengeTargetsDirty = true; MarkDirty();
            }
        }
    }

    /// <summary>消费工厂线程上传的事实，只统计开启后的设备产量和真实击杀。</summary>
    private static void DrainChallengeFacts() {
        while (ExplorationChallengeFacts.TryDequeue(out ChallengeFact fact)) {
            if (!ReferenceEquals(fact.World, GameMain.data)) { continue; }
            foreach (SignalChallenge c in ChallengeTickBuffer) {
                if (!Challenges.ContainsKey(c.MarkId)) { continue; }
                ExplorationMark mark = FindMark(c.MarkId);
                if (!c.Started || fact.Tick < c.StartTick || mark?.PlanetId != fact.PlanetId) { continue; }
                PlanetFactory factory = GameMain.galaxy.PlanetById(mark.PlanetId)?.factory;
                if (c.Kind == SignalChallengeKind.Combat && fact.Kind == ChallengeFactKind.Kill
                    && Vector3.Distance(fact.Position, mark.LocalPosition) <= ChallengeWorkRadius) {
                    c.Progress = Math.Min(c.Required, c.Progress + 1); MarkDirty();
                } else if (c.Kind == SignalChallengeKind.Production && factory != null && fact.EntityId > 0
                    && fact.EntityId < factory.entityPool.Length && factory.entityPool[fact.EntityId].id == fact.EntityId) {
                    if (fact.Kind == ChallengeFactKind.Build) {
                        if (!c.Machines.TryGetValue(fact.AssemblerId, out var tracked) || tracked.Entity != fact.EntityId) {
                            c.Machines[fact.AssemblerId] = (fact.EntityId, 0); challengeTargetsDirty = true; MarkDirty();
                        }
                    }
                    else if (fact.Kind == ChallengeFactKind.Produce && fact.RecipeId == c.RecipeId
                        && c.Machines.TryGetValue(fact.AssemblerId, out var machine) && machine.Entity == fact.EntityId) {
                        c.Machines[fact.AssemblerId] = (machine.Entity, (int)Math.Min(c.Required, (long)machine.Produced + fact.Count));
                        c.Progress = (int)Math.Min(c.Required, (long)c.Progress + fact.Count); MarkDirty();
                    }
                }
                if (c.Progress >= c.Required && (c.Kind != SignalChallengeKind.Production || CountWorkingMachines(c) >= c.RequiredMachines)) {
                    CompleteChallenge(mark, c);
                }
            }
        }
    }
}
