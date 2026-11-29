using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_PENETRATION)]
    public class ItemPenetrationPacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public int creatureId;
        [SyncedVar] public string partName;
        [SyncedVar] public Vector3 position;
        [SyncedVar] public Quaternion rotation;

        public ItemPenetrationPacket() { }

        internal ItemPenetrationPacket(int itemId, int creatureId = 0, string partName = "", Vector3 position = default, Quaternion rotation = default) {
            this.itemId = itemId;
            this.creatureId = creatureId;
            this.partName = partName;
            this.position = position;
            this.rotation = rotation;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;

            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.items.TryGetValue(itemId, out ItemNetworkData item)) return;
                item.penetration = creatureId > 0 ? this : null;
                item.networkItem?.UpdateItem();
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.items.TryGetValue(itemId, out ItemNetworkData item)) return true;
            if(creatureId != 0 && (!session.creatures.ContainsKey(creatureId) || string.IsNullOrEmpty(partName))) return true;

            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId) return true;
                item.penetration = creatureId > 0 ? this : null;
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
