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
        [SyncedVar] public int  poseOwnerRevision;

        public CreatureOwnerPacket() { }

        public CreatureOwnerPacket(int creatureId, bool owning, bool staticOwner = false, int poseOwnerRevision = 0) {
            this.creatureId  = creatureId;
            this.owning      = owning;
            this.staticOwner = staticOwner;
            this.poseOwnerRevision = poseOwnerRevision;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync) return;
                sync.syncData.creatures.TryGetValue(creatureId, out var creature);
                if(creature != null && poseOwnerRevision < creature.poseOwnerRevision) return;

                var owners = sync.syncData.owningCreatures;
                if(owning && !owners.Contains(creatureId)) owners.Add(creatureId);
                if(!owning) owners.Remove(creatureId);
                if(creature == null) return;
                creature.SetPoseOwnerRevision(poseOwnerRevision);
                creature.SetOwnership(owning, staticOwner);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var ampServer = ModManager.serverInstance;
            if(creatureId > 0 && ampServer.creatures.TryGetValue(creatureId, out var creature)) {
                lock(creature) {
                    if(ampServer.creatures.ContainsKey(creatureId)) ampServer.UpdateCreatureOwner(creature, client, staticOwner);
                }
            }
            
            return true;
        }
    }
}
