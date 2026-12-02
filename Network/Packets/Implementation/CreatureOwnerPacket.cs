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
            if(owning && !ModManager.clientSync.syncData.owningCreatures.Contains(creatureId)) ModManager.clientSync.syncData.owningCreatures.Add(creatureId);
            if(!owning && ModManager.clientSync.syncData.owningCreatures.Contains(creatureId)) ModManager.clientSync.syncData.owningCreatures.Remove(creatureId);
            
            if(ModManager.clientSync.syncData.creatures.ContainsKey(creatureId)) {
                ModManager.clientSync.syncData.creatures[creatureId].SetOwnership(owning, staticOwner);
            }
            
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
