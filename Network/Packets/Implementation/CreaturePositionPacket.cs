using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition(false, (byte) PacketType.CREATURE_POSITION)]
    public class CreaturePositionPacket : AMPPacket {
        [SyncedVar]       public int     creatureId;
        [SyncedVar]       public Vector3 position;
        [SyncedVar(true)] public float   rotationY;

        public CreaturePositionPacket() { }

        public CreaturePositionPacket(int creatureId, Vector3 position, float rotationY) {
            this.creatureId = creatureId;
            this.position   = position;
            this.rotationY   = rotationY;
        }

        public CreaturePositionPacket(CreatureNetworkData cnd)
            : this(creatureId: cnd.networkedId
                  , position:  cnd.position
                  , rotationY: cnd.rotationY
                  ) {

        }

        public override bool ProcessClient(NetamiteClient client) {
            if(ModManager.clientSync.syncData.creatures.ContainsKey(creatureId)) {
                CreatureNetworkData cnd = ModManager.clientSync.syncData.creatures[creatureId];
                if(cnd.isSpawning) return true;

                Dispatcher.Enqueue(() => {
                    cnd.Apply(this);
                    cnd.ApplyPositionToCreature();
                });
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.creatures.TryGetValue(creatureId, out var creature)) return true;
            lock(creature) {
                if(!session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId) return true;
                creature.Apply(this);
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
