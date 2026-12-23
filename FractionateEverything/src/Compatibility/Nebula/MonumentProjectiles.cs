using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using DSPCore;
using FE.Logic.Civilization.Monument;

namespace FE.Compatibility.Nebula;

/// <summary>主机发射的专属弹道只在客户端补视觉，奖励仍由主机抵达结算及文明快照决定。</summary>
internal static class MonumentProjectiles {
    private const string ProjectileId = DspCoreSync.Prefix + "monument-projectile";
    private const string CellId = DspCoreSync.Prefix + "monument-cell";
    private static readonly ConcurrentQueue<(GameData World, int Session, int Star, bool Rocket, byte[] Data)> Pending = new();
    private static int session;
    private static PacketSender projectileSender;
    private static PacketSender cellSender;

    internal static void Register(ModContext mod) {
        projectileSender = DspCoreSync.RegisterUpdate(mod, ProjectileId, reader => {
            if (reader.ReadString() != ChallengeNetwork.WorldId) { return; }
            Apply(reader.ReadInt32(), reader.ReadBoolean(), DspCoreSync.ReadBytes(reader, 116));
        });
        cellSender = DspCoreSync.RegisterUpdate(mod, CellId, reader => {
            if (reader.ReadString() != ChallengeNetwork.WorldId) { return; }
            int star = reader.ReadInt32(), layer = reader.ReadInt32(), shell = reader.ReadInt32();
            int index = reader.ReadInt32(), count = reader.ReadInt32();
            if (layer is >= 1 and <= 10 && count > 0) { MonumentManager.ApplyCell(star, layer, shell, index, count); }
        });
    }

    internal static void Send(int star, in SailBullet bullet) {
        int current = Volatile.Read(ref session);
        if (!Multiplayer.IsHost) { return; }
        Pending.Enqueue((GameMain.data, current, star, false, Multiplayer.Write(bullet.Export)));
    }

    internal static void Send(int star, in DysonRocket rocket) {
        int current = Volatile.Read(ref session);
        if (!Multiplayer.IsHost) { return; }
        Pending.Enqueue((GameMain.data, current, star, true, Multiplayer.Write(rocket.Export)));
    }

    internal static void SendCell(int star, int layer, int shell, int index, int count) {
        if (!Multiplayer.IsHost) { return; }
        cellSender?.Send(writer => {
            writer.Write(ChallengeNetwork.WorldId);
            writer.Write(star);
            writer.Write(layer);
            writer.Write(shell);
            writer.Write(index);
            writer.Write(count);
        });
    }

    /// <summary>工厂线程只提交弹道，主线程按当前世界与会话发送。玩家加入不会使在途弹道失效。</summary>
    internal static void Flush() {
        if (Pending.IsEmpty) { return; }
        GameData world = GameMain.data;
        string worldId = ChallengeNetwork.WorldId;
        while (Pending.TryDequeue(out var pending)) {
            if (!Multiplayer.IsHost || pending.Session != session || !ReferenceEquals(pending.World, world)) { continue; }
            projectileSender?.Send(writer => {
                writer.Write(worldId);
                writer.Write(pending.Star);
                writer.Write(pending.Rocket);
                DspCoreSync.WriteBytes(writer, pending.Data);
            });
        }
    }

    internal static void Clear() {
        Interlocked.Increment(ref session);
        while (Pending.TryDequeue(out _)) { }
    }

    private static void Apply(int star, bool isRocket, byte[] data) {
        // 可靠有序连接只发送一次，不创建未加载的远端戴森球，也不在客户端给建设贡献。
        DysonSphere[] spheres = GameMain.data?.dysonSpheres;
        if (spheres == null || star <= 0 || star > spheres.Length) { return; }
        DysonSphere sphere = spheres[star - 1];
        if (sphere == null || data.Length != (isRocket ? 92 : 116)) { return; }
        lock (sphere.dysonSphere_mx) {
            if (isRocket) {
                DysonRocket rocket = default;
                Multiplayer.Read(data, reader => rocket.Import(reader, sphere));
                if (rocket.nodeLayerId is < -10 or > -1 || rocket.planetId / 100 != star) { return; }
                MonumentFlight.AddRocket(sphere, rocket);
            } else {
                SailBullet bullet = default;
                Multiplayer.Read(data, reader => bullet.Import(reader, sphere));
                if (bullet.state >= 0 || !MonumentManager.MatrixIds.Contains(-bullet.state)) { return; }
                lock (sphere.swarm.bullet_pool_lock) {
                    int id = sphere.swarm.AddBullet(bullet, bullet.state);
                    bullet.id = id;
                    sphere.swarm.bulletPool[id] = bullet;
                }
            }
        }
    }
}
