using AMP.Data;
using AMP.Events;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System.Diagnostics;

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
            if(!session.creatures.TryGetValue(creatureId, out var creature)) return true;
            lock(creature) {
                if(!session.creatures.TryGetValue(creatureId, out var current) || current != creature) return true;
                if(change < 0) {
                    creature.lastDamager = client;
                    ServerEvents.InvokeOnCreatureDamaged(creature, change, client);
                }

                if(creature.Apply(this)) ServerEvents.InvokeOnCreatureKilled(creature, client);
                if(creature.health < 0) creature.health = -1;
                server.SendToAllExcept(this, client.ClientId);

                if(creature.health > 0 && !creature.staticOwner &&
                   change < -creature.maxHealth * Config.REQUIRED_DAMAGE_FOR_CREATURE_TRANSFER &&
                   session.creature_owner.TryGetValue(creatureId, out int owner) && owner != client.ClientId &&
                   (creature.lastOwnershipTransfer == 0 ||
                    Stopwatch.GetTimestamp() - creature.lastOwnershipTransfer >= Config.CREATURE_DAMAGE_TRANSFER_COOLDOWN * Stopwatch.Frequency)) {
                    session.UpdateCreatureOwner(creature, client);
                }
            }
            return true;
        }
    }
}
