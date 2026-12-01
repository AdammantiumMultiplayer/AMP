using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    /// <summary>
    /// Item got bought from / sold to the shop. Items for sale belong to the shopkeeper and have a price tag.
    /// </summary>
    [PacketDefinition((byte) PacketType.ITEM_SHOP_STATE)]
    public class ItemShopStatePacket : AMPPacket {
        [SyncedVar] public int  itemId;
        [SyncedVar] public bool forSale;

        public ItemShopStatePacket() { }

        public ItemShopStatePacket(int itemId, bool forSale) {
            this.itemId  = itemId;
            this.forSale = forSale;
        }

        public ItemShopStatePacket(ItemNetworkData ind)
            : this(itemId: ind.networkedId, forSale: ind.forSale) {
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(ModManager.clientSync.syncData.items.ContainsKey(itemId)) {
                ItemNetworkData ind = ModManager.clientSync.syncData.items[itemId];
                ind.forSale = forSale;

                Dispatcher.Enqueue(() => {
                    ind.ApplyShopState();
                });
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(itemId > 0 && ModManager.serverInstance.items.ContainsKey(itemId)) {
                ItemNetworkData ind = ModManager.serverInstance.items[itemId];
                ind.forSale = forSale;

                Log.Debug(Defines.SERVER, $"{client.ClientName} {(forSale ? "sold" : "bought")} item {ind.dataId} ({ind.networkedId}).");
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
