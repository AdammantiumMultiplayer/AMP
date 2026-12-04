using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_SNAPPING_UNSNAP)]
    public class ItemUnsnapPacket : AMPPacket {
        [SyncedVar] public int itemId;

        public ItemUnsnapPacket() { }

        public ItemUnsnapPacket(int itemId) {
            this.itemId = itemId;
        }

        public ItemUnsnapPacket(ItemNetworkData ind) 
            : this(itemId: ind.networkedId) {

        }

        public override bool ProcessClient(NetamiteClient client) {
            ModManager.clientSync?.QueueItemGripUpdate(itemId, Array.Empty<ItemHoldingState>());
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.items.TryGetValue(itemId, out var item)) return true;
            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId) return true;
                item.Apply(this);
                Log.Debug(Defines.SERVER, $"Unsnapped item {item.dataId}.");
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
