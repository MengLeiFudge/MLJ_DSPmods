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
    private sealed class MechaPacket {
        public MechaRecord Data { get; } = new();
    }

    private sealed class MechaRecord {
        public StorageComponent Inventory { get; set; } = Empty<StorageComponent>();
        public DeliveryPackage DeliveryPackage { get; set; } = Empty<DeliveryPackage>();
    }

    private sealed class RecordingTransport : IMultiplayerSessionTransport, IMultiplayerPlayerInventoryProvider,
        IMultiplayerPlayerStateProvider {
        public MechaRecord Remote;

        public bool TryGetPlayerInventory(ushort playerId, out PlayerInventorySnapshot snapshot) {
            snapshot = new(playerId == 9 ? (ushort)7 : playerId, "remote", playerId != 8,
                Remote?.Inventory, Remote?.DeliveryPackage, 0);
            return playerId != 10;
        }

        public bool TryGetPlayerState(ushort playerId, out MultiplayerPlayerState state) {
            state = new(playerId, 101, 1, 10, 20, 30, 0, 0, 0, "remote");
            return playerId != 11;
        }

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
        var registered = Options.Scope(Owner).GetAll().OrderBy(o => o.Order).ToArray();
        Check(registered.Select(o => (o.Section, o.Key)).SequenceEqual(new[] {
            ("Miscellaneous", "LeftClickTakeCount"), ("Miscellaneous", "RightClickTakeCount"),
            ("Miscellaneous", "ExtractTarget"), ("Miscellaneous", "TakeItemPriority"),
            ("Miscellaneous", "DownloadThreshold"), ("Miscellaneous", "UploadThreshold"),
            ("Miscellaneous", "EnableConfirmationDialog"), ("Miscellaneous", "PackageLogistic"),
            ("Item Interaction", "Show Not Stored Item"),
        }), "共享偏好保留全部九项注册");
        Check(registered.All(o => !o.ShowInSettingsPage), "FE 自有面板承载设置，不向原版模组设置页重复暴露");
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

    private static void VerifyStackRequests(RecordingTransport transport) {
        var recovery = TypeOf("Civilization.CivilizationRecoveryManager").GetField("starterKitRecovered", Static);
        var read = typeof(MaterialLeases).GetMethod("Read", Static).CreateDelegate<Func<BinaryReader, MaterialLeasePacket>>();
        var item = LDB.items.Select(1001);
        int original = item.StackSize;
        object recovered = recovery.GetValue(null);
        bool enabled = true;
        var mod = DspCore.Mod(Owner + ".tests");
        mod.StackModifier("inventory", StackScope.PlayerInventory, StackModifierKind.Multiply, 3, item.ID, isEnabled: () => enabled);
        mod.StackModifier("box", StackScope.StorageBox, StackModifierKind.Multiply, 5, item.ID, isEnabled: () => enabled);
        try {
            recovery.SetValue(null, true);
            item.StackSize = 100;
            Stacks.Refresh();
            DataCenterInventory.ClickToMoveModDataItem(item.ID, false);
            Multiplayer.Read(transport.Sent.Single().Data, r => Check(read(r).Wanted == 300 * FE.Configuration.ModSettings.RightClickTakeCount,
                "手动提取按背包单格容量计算组数，独立于储物箱倍率"));
            transport.Sent.Clear();
            MaterialLeases.EndSession();
            MaterialLeases.RequestManual(item.ID, 1);
            Multiplayer.Read(transport.Sent.Single().Data, r => Check(read(r).Wanted == 300, "联机预申请至少覆盖背包一组"));
        } finally {
            enabled = false;
            item.StackSize = original;
            recovery.SetValue(null, recovered);
            Stacks.Refresh();
            MaterialLeases.EndSession();
            transport.Sent.Clear();
        }
    }

    private static void VerifyPendingInventory(RecordingTransport transport) {
        var sync = typeof(MemoryDeliverySync);
        var receive = sync.GetMethod("PreservePendingInventory", Static).CreateDelegate<Action<object>>();
        var commit = sync.GetMethod("SetInventory", Static).CreateDelegate<Action<object, StorageComponent, DeliveryPackage>>();
        var waiting = (System.Collections.IDictionary)sync.GetField("AwaitingConfirmation", Static).GetValue(null);
        var find = sync.GetMethod("TryGetMecha", Static);
        object CurrentRecord() {
            transport.TryGetPlayerInventory(7, out var snapshot);
            object[] args = [snapshot, null];
            return (bool)find.Invoke(null, args) ? args[1] : null;
        }
        var data = sync.GetField("mechaDataProperty", Static);
        var inventory = sync.GetField("inventoryProperty", Static);
        var delivery = sync.GetField("deliveryProperty", Static);
        try {
            data.SetValue(null, typeof(MechaPacket).GetProperty(nameof(MechaPacket.Data)));
            inventory.SetValue(null, typeof(MechaRecord).GetProperty(nameof(MechaRecord.Inventory)));
            delivery.SetValue(null, typeof(MechaRecord).GetProperty(nameof(MechaRecord.DeliveryPackage)));
            var first = new MechaPacket();
            transport.Remote = first.Data;
            string ready = Owner + "/memory-delivery-ready";
            byte[] world = Multiplayer.Write(w => w.Write(string.Empty));
            Multiplayer.DispatchHostRelay(ready, world, new(7, false));
            Check(transport.Sent.Count == 0, "首次机甲同步前不允许客户端暂扣");
            receive(first);
            Multiplayer.DispatchHostRelay(ready, world, new(7, false));
            var reply = transport.Sent.Single();
            Check(reply.Player == 7 && reply.Id == ready && reply.Data.SequenceEqual(world), "主机仅向申请人确认库存可写");
            var readyFlag = sync.GetField("hostInventoryReady", Static);
            var host = Multiplayer.Session;
            Multiplayer.NotifySessionChanged(new(true, false, true, 7, []));
            Multiplayer.DispatchPacket(ready, world, new(8, false));
            Multiplayer.DispatchPacket(ready, Multiplayer.Write(w => w.Write("other")), new(1, true));
            Check(!(bool)readyFlag.GetValue(null), "拒绝其他客户端和其他世界的交付许可");
            Multiplayer.DispatchPacket(ready, reply.Data, new(1, true));
            Check((bool)readyFlag.GetValue(null), "接受当前主机的交付许可");
            Multiplayer.NotifySessionChanged(host);
            var current = CurrentRecord();
            Check(current == first.Data, "记录首次机甲同步");
            var settled = new MechaRecord();
            commit(current, settled.Inventory, settled.DeliveryPackage);
            Check(CurrentRecord() == first.Data, "交付后可连续写回");
            waiting.Add((ushort)7, ("pending", settled.Inventory, settled.DeliveryPackage));
            var unrelated = new MechaPacket();
            receive(unrelated);
            Check(unrelated.Data.Inventory != settled.Inventory, "其他玩家不受交付保护影响");
            var next = new MechaPacket();
            transport.Remote = next.Data;
            receive(next);
            Check(next.Data.Inventory == settled.Inventory && next.Data.DeliveryPackage == settled.DeliveryPackage
                && CurrentRecord() == next.Data, "保留待确认库存并更新写回目标");
        } finally {
            MemoryDeliverySync.ClearSessionState();
            transport.Remote = null;
            data.SetValue(null, null);
            inventory.SetValue(null, null);
            delivery.SetValue(null, null);
        }
    }

    private static void VerifySoftMultiplayer() {
        int before = checks;
        Check(!Multiplayer.HasTransport && !NebulaMultiplayerModAPI.IsMultiplayerActive
            && !NebulaMultiplayerModAPI.RequestExplorationClaim(1), "单机无需联机组件");
        static bool IsMultiplayerDependency(AssemblyName assembly) =>
            assembly.Name.StartsWith("Nebula", StringComparison.OrdinalIgnoreCase) || assembly.Name == "DSPCore.NebulaAdapter";
        Check(!Mod.GetReferencedAssemblies().Any(IsMultiplayerDependency), "FE 无联机程序集硬依赖");
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => IsMultiplayerDependency(a.GetName())),
            "FE 在加载适配器前注册全部收发入口");
        foreach (string id in new[] { "civilization-action", "analysis-target", "challenge-route", "metadata-exchange",
                     "station-mode", "monument-star", "material-lease", "memory-delivery-ready", "memory-delivery", "center-item-change",
                     "center-item-change-long", "building-change" }) {
            Check(Multiplayer.TryGetHostRelay(Owner + "/" + id, out var relay) && relay.OwnerModGuid == Owner, id);
        }
        foreach (string id in new[] { "monument-star", "monument-projectile", "monument-cell", "exploration-recovery",
                     "material-lease", "memory-delivery-ready", "memory-delivery-result", "center-item-change", "center-item-change-long", "building-change" }) {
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
            var append = Mod.GetType("FE.Compatibility.Nebula.RemotePlayers", true).GetMethod("AppendActive", Static)
                .CreateDelegate<Action<List<(int Id, VectorLF3 Position, int Planet)>>>();
            var active = new List<(int Id, VectorLF3 Position, int Planet)>();
            Multiplayer.NotifySessionChanged(new(true, false, true, 1, [7]));
            append(active);
            Check(active.Count == 0, "客户端不代替主机统计远端玩家");
            VerifyStackRequests(transport);
            Multiplayer.NotifySessionChanged(new(true, true, false, 1, [0, 1, 7, 8, 9, 10, 11]));
            append(active);
            Check(active.Count == 1 && active[0].Id == 7 && active[0].Planet == 101 && active[0].Position.z == 30,
                "排除本机、断线、身份不符、缺失背包快照或位置的玩家");
            VerifyPendingInventory(transport);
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
