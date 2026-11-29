using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_HELD_STAB)]
    public class ItemHeldStabPacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public int holderId;
        [SyncedVar] public int creatureId;
        [SyncedVar] public int colliderGroup;
        [SyncedVar] public int colliderIndex;

        public ItemHeldStabPacket() { }

        internal ItemHeldStabPacket(int itemId, int holderId = 0, int creatureId = 0, int colliderGroup = 0, int colliderIndex = -1) {
            this.itemId = itemId;
            this.holderId = holderId;
            this.creatureId = creatureId;
            this.colliderGroup = colliderGroup;
            this.colliderIndex = colliderIndex;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;

            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.items.TryGetValue(itemId, out ItemNetworkData item)) return;
                item.heldStab = creatureId > 0 ? this : null;
                item.networkItem?.UpdateItem();
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.items.TryGetValue(itemId, out ItemNetworkData item)) return true;
            if(creatureId != 0 && (holderId != client.ClientId || colliderGroup < 0 || colliderIndex < -1 ||
               !session.creatures.ContainsKey(creatureId))) return true;

            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId) return true;
                item.heldStab = creatureId > 0 ? this : null;
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
