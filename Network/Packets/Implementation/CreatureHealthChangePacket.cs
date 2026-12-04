using AMP.Data;
using AMP.Events;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_HEALTH_CHANGE)]
    public class CreatureHealthChangePacket : AMPPacket {
        [SyncedVar]       public int   creatureId;
        [SyncedVar(true)] public float change;

        public CreatureHealthChangePacket() { }

        public CreatureHealthChangePacket(int creatureId, float change) {
            this.creatureId = creatureId;
            this.change     = change;
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(ModManager.clientSync.syncData.creatures.ContainsKey(creatureId)) {
                CreatureNetworkData cnd = ModManager.clientSync.syncData.creatures[creatureId];
                cnd.Apply(this);
                Dispatcher.Enqueue(() => {
                    cnd.ApplyHealthToCreature();
                });
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.creatures.TryGetValue(creatureId, out var cnd)) return true;
            lock(cnd) {
                if(change < 0) {
                    cnd.lastDamager = client;
                    ServerEvents.InvokeOnCreatureDamaged(cnd, change, client);
                }

                if(cnd.Apply(this)) {
                    ServerEvents.InvokeOnCreatureKilled(cnd, client);
                }

                if(cnd.health < 0) cnd.health = -1;

                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
