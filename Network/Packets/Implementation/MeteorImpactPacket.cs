using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.METEOR_IMPACT)]
    public class MeteorImpactPacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public Vector3 position;
        [SyncedVar] public Vector3 normal;

        public MeteorImpactPacket() { }

        internal MeteorImpactPacket(int itemId, Vector3 position, Vector3 normal) {
            this.itemId = itemId;
            this.position = position;
            this.normal = normal;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;

            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync) return;
                if(sync.syncData.items.TryGetValue(itemId, out ItemNetworkData item) &&
                   item.isMagicProjectile && item.dataId == MeteorVisuals.ItemId) {
                    if(item.meteorImpacted) return;
                    item.meteorImpacted = true;
                    if(item.clientsideItem != null) item.clientsideItem.GetComponent<MeteorVisuals>()?.EndFlight();
                }
                if(!LevelInfo.IsLoading() && LevelInfo.IsInActiveArea(position)) MeteorVisuals.PlayImpact(position, normal);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!client.greeted || !IsFinite(position) || !IsFinite(normal) || normal.sqrMagnitude == 0f) return true;
            if(itemId > 0 && session.items.TryGetValue(itemId, out ItemNetworkData item) &&
               (!item.isMagicProjectile || item.dataId != MeteorVisuals.ItemId ||
                !session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId)) return true;

            server.SendToAllExcept(this, client.ClientId);
            return true;
        }

        private static bool IsFinite(Vector3 value) {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) && !float.IsNaN(value.y) &&
                   !float.IsInfinity(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}
