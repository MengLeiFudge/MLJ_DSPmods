using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using FE.Logic.Civilization.Monument;
using NebulaAPI;
using NebulaAPI.Networking;
using NebulaAPI.Packets;

namespace FE.Compatibility.Nebula;

/// <summary>主机发射的专属弹道只在客户端补视觉；奖励仍由主机抵达结算及文明快照决定。</summary>
internal static class MonumentProjectiles {
    private static readonly ConcurrentQueue<(GameData World, object Network, MonumentProjectilePacket Packet)> Pending = new();

    internal static void Send(int star, in SailBullet bullet) {
        if (!NebulaModAPI.IsMultiplayerActive || NebulaMultiplayerModAPI.IsClient) { return; }
        var network = NebulaModAPI.MultiplayerSession?.Network;
        if (network == null) { return; }
        using var stream = new MemoryStream(116);
        using var writer = new BinaryWriter(stream);
        bullet.Export(writer);
        Pending.Enqueue((GameMain.data, network, new MonumentProjectilePacket {
            Star = star, Data = stream.ToArray(),
        }));
    }

    internal static void Send(int star, in DysonRocket rocket) {
        if (!NebulaModAPI.IsMultiplayerActive || NebulaMultiplayerModAPI.IsClient) { return; }
        var network = NebulaModAPI.MultiplayerSession?.Network;
        if (network == null) { return; }
        using var stream = new MemoryStream(92);
        using var writer = new BinaryWriter(stream);
        rocket.Export(writer);
        Pending.Enqueue((GameMain.data, network, new MonumentProjectilePacket {
            Star = star, Rocket = true, Data = stream.ToArray(),
        }));
    }

    internal static void SendCell(int star, int layer, int shell, int index, int count) {
        if (!NebulaModAPI.IsMultiplayerActive || NebulaMultiplayerModAPI.IsClient) { return; }
        NebulaModAPI.MultiplayerSession?.Network?.SendPacket(new MonumentCellPacket {
            World = ChallengeNetwork.WorldId, Star = star, Layer = layer, Shell = shell, Index = index, Count = count,
        });
    }

    /// <summary>工厂线程只提交弹道，主线程按当前世界与连接发送。</summary>
    internal static void Flush() {
        if (Pending.IsEmpty) { return; }
        var network = NebulaModAPI.MultiplayerSession?.Network;
        GameData world = GameMain.data;
        string worldId = ChallengeNetwork.WorldId;
        while (Pending.TryDequeue(out var pending)) {
            if (network == null || !ReferenceEquals(pending.Network, network) || !ReferenceEquals(pending.World, world)) { continue; }
            pending.Packet.World = worldId;
            network.SendPacket(pending.Packet);
        }
    }

    internal static void Clear() { while (Pending.TryDequeue(out _)) { } }

    internal static void Apply(MonumentProjectilePacket packet) {
        // 可靠有序连接只发送一次；不创建未加载的远端戴森球，也不在客户端给建设贡献。
        DysonSphere[] spheres = GameMain.data?.dysonSpheres;
        if (spheres == null || packet.Star <= 0 || packet.Star > spheres.Length) { return; }
        DysonSphere sphere = spheres[packet.Star - 1];
        if (sphere == null || packet.Data == null || packet.Data.Length != (packet.Rocket ? 92 : 116)) { return; }
        using var stream = new MemoryStream(packet.Data, false);
        using var reader = new BinaryReader(stream);
        lock (sphere.dysonSphere_mx) {
            if (packet.Rocket) {
                DysonRocket rocket = default;
                rocket.Import(reader, sphere);
                if (rocket.nodeLayerId is < -10 or > -1 || rocket.planetId / 100 != packet.Star) { return; }
                MonumentFlight.AddRocket(sphere, rocket);
            } else {
                SailBullet bullet = default;
                bullet.Import(reader, sphere);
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

/// <summary>仅主机下发的完整原版弹道字段，来源矩阵由state保留。</summary>
public sealed class MonumentProjectilePacket {
    public string World { get; set; }
    public int Star { get; set; }
    public bool Rocket { get; set; }
    public byte[] Data { get; set; }
}

[RegisterPacketProcessor]
public sealed class MonumentProjectileProcessor : BasePacketProcessor<MonumentProjectilePacket> {
    public override void ProcessPacket(MonumentProjectilePacket packet, INebulaConnection connection) {
        if (!IsHost && packet?.World == ChallengeNetwork.WorldId) { MonumentProjectiles.Apply(packet); }
    }
}

/// <summary>主机已建细胞的绝对数量；晚于球体快照或重复到达时不重复建设。</summary>
public sealed class MonumentCellPacket {
    public string World { get; set; }
    public int Star { get; set; }
    public int Layer { get; set; }
    public int Shell { get; set; }
    public int Index { get; set; }
    public int Count { get; set; }
}

[RegisterPacketProcessor]
public sealed class MonumentCellProcessor : BasePacketProcessor<MonumentCellPacket> {
    public override void ProcessPacket(MonumentCellPacket packet, INebulaConnection connection) {
        if (!IsHost && packet?.World == ChallengeNetwork.WorldId && packet.Layer is >= 1 and <= 10 && packet.Count > 0) {
            MonumentManager.ApplyCell(packet.Star, packet.Layer, packet.Shell, packet.Index, packet.Count);
        }
    }
}
