using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DSPCore;
using FE.Compatibility.Nebula;
using FE.Logic.DataCenter;
using FE.Logic.Items;

internal static partial class Program {
    private sealed class RecordingTransport : IMultiplayerSessionTransport {
        public MultiplayerSessionState Session => MultiplayerSessionState.Inactive;
        public bool IsHandlingRemoteRequest => false;
        public ushort RemoteRequestAuthor => 0;
        public readonly List<(string Route, ushort Player, string Id, byte[] Data)> Sent = [];

        public bool SendPacket(string id, byte[] data, MultiplayerSendTarget target, int targetId) {
            Sent.Add(("broadcast", 0, id, data));
            return true;
        }
        public bool SendHostRelay(string id, byte[] data) {
            Sent.Add(("host", 0, id, data));
            return true;
        }
        public bool SendPacketToPlayer(string id, byte[] data, ushort player) {
            Sent.Add(("player", player, id, data));
            return true;
        }
        public bool SendPacketToOthers(string id, byte[] data, ushort excluded) {
            Sent.Add(("others", excluded, id, data));
            return true;
        }
        public bool RequestPlanetData(string id, int planetId) => false;
    }

    private static void VerifyJoinSync() {
        // 入房数据包含物流阈值。离线测试只绑定默认配置，不读写玩家配置。
        FE.Configuration.ModSettings.LoadConfig(new BepInEx.Configuration.ConfigFile(
            Path.Combine(AppContext.BaseDirectory, "MultiplayerChecks.cfg"), false) { SaveOnConfigSet = false });
        var plugin = Empty<FE.FractionateEverything>();
        typeof(FE.FractionateEverything).GetMethod("RegisterMultiplayerSync", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(plugin, null);
        var sync = Multiplayer.GetAdapterSnapshot().ModSyncs.Single(x => x.ModGuid == Owner);
        DataCenterInventory.ManualUploadCount = 123;
        byte[] join = Multiplayer.Write(sync.ExportJoinState);
        DataCenterInventory.ManualUploadCount = 0;
        Multiplayer.Read(join, r => {
            Check(r.ReadInt32() == NebulaMultiplayerModAPI.ProtocolVersion && r.ReadString().Length == 64
                && r.ReadInt32() == FE.Lifecycle.FeatureSaveRegistry.CurrentVersion, "入房协议、丰碑帆签名和存档版本");
        });
        foreach (int offset in new[] { 0, sizeof(int) + 1 }) {
            join[offset] ^= 1;
            bool rejected = false;
            try { Multiplayer.Read(join, sync.ImportJoinState); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && DataCenterInventory.ManualUploadCount == 0, "拒绝不匹配的联机协议或丰碑帆签名");
            join[offset] ^= 1;
        }
        Multiplayer.NotifySessionChanged(new(true, false, true, 7, []));
        try {
            Multiplayer.Read(join, sync.ImportJoinState);
            plugin.IntoOtherSave();
            Check(DataCenterInventory.ManualUploadCount == 123, "客户端入房状态保留至读档完成");
        } finally {
            Multiplayer.NotifySessionChanged(MultiplayerSessionState.Inactive);
            DataCenterInventory.ManualUploadCount = 0;
        }
    }

    private static void VerifyDeliveryPackets() {
        var write = typeof(MemoryDeliverySync).GetMethod("WriteRequest", Static)
            .CreateDelegate<Action<BinaryWriter, MemoryDeliveryPacket>>();
        var read = typeof(MemoryDeliverySync).GetMethod("ReadRequest", Static)
            .CreateDelegate<Func<BinaryReader, MemoryDeliveryPacket>>();
        var request = new MemoryDeliveryPacket {
            World = "123:456", RequestId = Guid.NewGuid().ToString("N"), MarkId = 9, Count = 120, Inc = 300,
            InventoryBefore = new byte[200040], DeliveryBefore = [1, 2, 3], TakePriority = [2, 0, 1],
            SubspaceCount = 50, SubspaceInc = 150,
        };
        request.InventoryBefore[200039] = 17;
        foreach (bool confirm in new[] { false, true }) {
            request.Confirm = confirm;
            Multiplayer.Read(Multiplayer.Write(w => write(w, request)), r => {
                var copy = read(r);
                Check(copy.World == request.World && copy.RequestId == request.RequestId && copy.Confirm == confirm
                    && r.BaseStream.Position == r.BaseStream.Length, "交付请求与确认流水");
                if (confirm) { return; }
                Check(copy.MarkId == 9 && copy.Count == 120 && copy.Inc == 300 && copy.SubspaceCount == 50
                    && copy.SubspaceInc == 150 && copy.TakePriority.SequenceEqual(request.TakePriority)
                    && copy.InventoryBefore.SequenceEqual(request.InventoryBefore)
                    && copy.DeliveryBefore.SequenceEqual(request.DeliveryBefore), "交付背包与核销额度往返");
            });
        }
    }

    private static void VerifySoftMultiplayer() {
        int before = checks;
        Check(!Multiplayer.HasTransport && !NebulaMultiplayerModAPI.IsMultiplayerActive
            && !NebulaMultiplayerModAPI.RequestExplorationClaim(1), "单机无需联机组件");
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "NebulaAPI" or "DSPCore.NebulaAdapter"),
            "FE 在加载适配器前注册全部收发入口");
        foreach (string id in new[] { "civilization-action", "analysis-target", "challenge-route", "metadata-exchange",
                     "station-mode", "monument-star", "material-lease", "memory-delivery", "center-item-change",
                     "center-item-change-long", "building-change" }) {
            Check(Multiplayer.TryGetHostRelay(Owner + "/" + id, out var relay) && relay.OwnerModGuid == Owner, id);
        }
        foreach (string id in new[] { "monument-star", "monument-projectile", "monument-cell", "exploration-recovery",
                     "material-lease", "memory-delivery-result", "center-item-change", "center-item-change-long", "building-change" }) {
            Check(Multiplayer.TryGetPacket(Owner + "/" + id, out var packet) && packet.OwnerModGuid == Owner, id);
        }

        VerifyJoinSync();
        VerifyDeliveryPackets();
        var transport = new RecordingTransport();
        var client = new MultiplayerSessionState(true, false, true, 7, []);
        var host = new MultiplayerSessionState(true, true, false, 1, [7, 8]);
        const int item = 1001;
        var allowed = (bool[])typeof(ItemManager).GetField("uploadableItems", Static).GetValue(null);
        bool original = allowed[item];
        long[] counts = DataCenterInventory.centerItemCount, points = DataCenterInventory.centerItemInc;
        long count = counts[item], inc = points[item];
        Multiplayer.RegisterTransport(transport);
        try {
            allowed[item] = true;
            foreach (bool wide in new[] { false, true }) {
                transport.Sent.Clear();
                Multiplayer.NotifySessionChanged(client);
                counts[item] = points[item] = 0;
                long amount = wide ? 3000000000L : 23;
                if (wide) { DataCenterInventory.AddItemToModData(item, amount, amount * 2, manual: true); }
                else { DataCenterInventory.AddItemToModData(item, (int)amount, (int)amount * 2, manual: true); }
                var request = transport.Sent.Single();
                Check(request.Route == "host" && request.Data.Length == (wide ? 20 : 12), "手动上传字段宽度");
                counts[item] = points[item] = 0;
                Multiplayer.NotifySessionChanged(host);
                Multiplayer.DispatchHostRelay(request.Id, request.Data, new(0, false));
                Multiplayer.DispatchHostRelay(request.Id, request.Data, new(9, false));
                Multiplayer.DispatchHostRelay(request.Id, request.Data, new(7, true, true));
                Check(counts[item] == 0 && transport.Sent.Count == 1, "拒绝未知来源及本机回送");
                Multiplayer.DispatchHostRelay(request.Id, request.Data, new(7, false));
                var forward = transport.Sent.Last();
                Check(counts[item] == amount && points[item] == amount * 2 && transport.Sent.Count == 2
                    && forward.Route == "others" && forward.Player == 7 && forward.Data.SequenceEqual(request.Data), "主机核验后排除发起者");
                byte[] debit = Multiplayer.Write(w => {
                    w.Write(item);
                    if (wide) { w.Write(-amount); w.Write(-amount * 2); }
                    else { w.Write(-(int)amount); w.Write(-(int)amount * 2); }
                });
                Multiplayer.DispatchHostRelay(request.Id, debit, new(7, false));
                Check(counts[item] == amount && transport.Sent.Count == 2, "主机拒绝直接提取");
                Multiplayer.NotifySessionChanged(client);
                counts[item] = points[item] = 0;
                Multiplayer.DispatchPacket(forward.Id, forward.Data, new(8, false));
                Check(counts[item] == 0, "客户端拒绝非主机增量");
                Multiplayer.DispatchPacket(forward.Id, forward.Data, new(1, true));
                Check(counts[item] == amount && points[item] == amount * 2 && transport.Sent.Count == 2, "客户端应用增量且不回发");
            }
            Multiplayer.NotifySessionChanged(host);
            transport.Sent.Clear();
            typeof(NebulaMultiplayerModAPI).GetMethod("OnPlayerJoined", Static).Invoke(null, [(ushort)8]);
            Check(transport.Sent.Count == 2 && transport.Sent.All(p => p.Route == "player" && p.Player == 8)
                && transport.Sent[0].Id == Owner + "/civilization-state" && transport.Sent[1].Id == Owner + "/advanced-tower-state"
                && transport.Sent[1].Data[0] == 1, "中途加入仅向新玩家发送两份全量快照");
            Multiplayer.NotifySessionChanged(client);
            counts[item] = points[item] = 0;
            foreach (var packet in transport.Sent) {
                Multiplayer.DispatchPacket(packet.Id, packet.Data, new(1, true));
            }
            Check(counts[item] == 3000000000L && points[item] == 6000000000L, "加入快照恢复大额库存与增产点");
        } finally {
            Multiplayer.UnregisterTransport(transport);
            allowed[item] = original;
            counts[item] = count;
            points[item] = inc;
        }
        Console.WriteLine($"PASS {checks - before} soft multiplayer checks");
    }
}
