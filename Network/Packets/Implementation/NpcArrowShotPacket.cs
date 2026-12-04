using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_ARROW_SHOT)]
    public class NpcArrowShotPacket : ItemPositionPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public int bowId;

        public NpcArrowShotPacket() { }

        internal NpcArrowShotPacket(int creatureId, int bowId, Item arrow)
            : base(NetworkData.GetDataTimestamp(), 0, arrow.transform.position, arrow.transform.eulerAngles,
                   arrow.physicBody.velocity, arrow.physicBody.angularVelocity) {
            this.creatureId = creatureId;
            this.bowId = bowId;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || !session.creature_owner.TryGetValue(creatureId, out int npcOwner) || npcOwner != client.ClientId ||
               !session.items.TryGetValue(itemId, out var item) || item.isMagicProjectile ||
               !IsFinite(position) || !IsFinite(rotation) || !IsFinite(velocity) || !IsFinite(angularVelocity)) return true;
            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int arrowOwner) || arrowOwner != client.ClientId ||
                   timestamp <= item.lastNpcShotTimestamp) return true;
                if(bowId > 0 && (!session.item_owner.TryGetValue(bowId, out int bowOwner) || bowOwner != client.ClientId))
                    bowId = 0;
                item.ApplyNpcShot(this);
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.items.TryGetValue(itemId, out var item) ||
                   item.clientsideId > 0 || timestamp <= item.lastNpcShotTimestamp) return;

                item.ApplyNpcShot(this);
                item.pendingNpcShot = this;
                item.ApplyPendingNpcShot();
                if(bowId > 0 && sync.syncData.items.TryGetValue(bowId, out var bow)) {
                    lock(bow) {
                        if(timestamp > bow.lastBowDrawTimestamp) {
                            bow.lastBowDrawTimestamp = timestamp;
                            bow.bowPullRatio = 0f;
                        }
                    }
                }
                Log.Debug(Defines.CLIENT, $"NPC {creatureId} fired arrow {itemId} from bow {bowId}.");
            });
            return true;
        }

        private static bool IsFinite(Vector3 value) {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value) {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
