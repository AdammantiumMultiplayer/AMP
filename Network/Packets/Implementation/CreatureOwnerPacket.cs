using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_OWNER)]
    public class CreatureOwnerPacket : AMPPacket {
        [SyncedVar] public int  creatureId;
        [SyncedVar] public bool owning;
        [SyncedVar] public bool staticOwner;

        public CreatureOwnerPacket() { }

        public CreatureOwnerPacket(int creatureId, bool owning, bool staticOwner = false) {
            this.creatureId  = creatureId;
            this.owning      = owning;
            this.staticOwner = staticOwner;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync) return;
                var owners = sync.syncData.owningCreatures;
                if(owning && !owners.Contains(creatureId)) owners.Add(creatureId);
                if(!owning) owners.Remove(creatureId);
                if(sync.syncData.creatures.TryGetValue(creatureId, out var creature))
                    creature.SetOwnership(owning, staticOwner);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var ampServer = ModManager.serverInstance;
            if(owning && creatureId > 0 && ampServer.creatures.TryGetValue(creatureId, out var creature)) {
                lock(creature) {
                    if(!ampServer.creatures.TryGetValue(creatureId, out var current) || current != creature) return true;
                    if(!staticOwner && (!ampServer.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId))
                        return true;
                    ampServer.UpdateCreatureOwner(creature, client, staticOwner);
                }
            }
            
            return true;
        }
    }
}
