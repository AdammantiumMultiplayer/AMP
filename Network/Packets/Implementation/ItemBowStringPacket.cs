using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    /// <summary>
    /// How far the string of a bow is drawn (0 = rest, 1 = fully drawn), see NetworkBowString
    /// </summary>
    [PacketDefinition(false, (byte) PacketType.ITEM_BOW_STRING)]
    public class ItemBowStringPacket : AMPPacket {
        [SyncedVar]       public int   itemId;
        [SyncedVar(true)] public float pullRatio;
        [SyncedVar]       public long timestamp;

        public ItemBowStringPacket() { }

        public ItemBowStringPacket(int itemId, float pullRatio) {
            this.itemId    = itemId;
            this.pullRatio = pullRatio;
            timestamp = NetworkData.GetDataTimestamp();
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync != null && sync.syncData.items.TryGetValue(itemId, out var bow)) {
                // Gets applied every frame by NetworkBowString
                lock(bow) {
                    if(timestamp <= bow.lastBowDrawTimestamp) return true;
                    bow.lastBowDrawTimestamp = timestamp;
                    bow.bowPullRatio = pullRatio;
                }
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(itemId > 0 && ModManager.serverInstance.items.ContainsKey(itemId)) {
                int owner;
                if(!ModManager.serverInstance.item_owner.TryGetValue(itemId, out owner) || owner != client.ClientId) return true;

                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
