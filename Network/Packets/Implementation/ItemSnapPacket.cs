using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_SNAPPING_SNAP)]
    public class ItemSnapPacket : AMPPacket {
        [SyncedVar] public int  itemId;
        [SyncedVar] public ItemHoldingState[] itemHoldingStates;

        public ItemSnapPacket() { }

        public ItemSnapPacket(int itemId, ItemHoldingState[] itemHoldingStates) {
            this.itemId            = itemId;
            this.itemHoldingStates = itemHoldingStates;
        }

        public ItemSnapPacket(ItemNetworkData ind) 
            : this( itemId:           ind.networkedId
                  , itemHoldingStates:ind.holdingStates
                  ){

        }

        public override bool ProcessClient(NetamiteClient client) {
            ModManager.clientSync?.QueueItemGripUpdate(itemId, itemHoldingStates);
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(itemHoldingStates == null || itemHoldingStates.Length == 0) return true;
            foreach(var state in itemHoldingStates) {
                if(state == null || float.IsNaN(state.axisPosition) || float.IsInfinity(state.axisPosition)) return true;
            }
            var session = ModManager.serverInstance;
            if(!session.items.TryGetValue(itemId, out var item)) return true;
            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId) return true;
                item.Apply(this);
                Log.Debug(Defines.SERVER, $"Snapped item {item.dataId} to {item.holdingStatesInfo}.");
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
