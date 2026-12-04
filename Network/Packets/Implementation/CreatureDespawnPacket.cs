using AMP.Data;
using AMP.Events;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_DESPAWN)]
    public class CreatureDepawnPacket : AMPPacket {
        [SyncedVar] public int creatureId;

        public CreatureDepawnPacket() { }

        public CreatureDepawnPacket(int creatureId) {
            this.creatureId = creatureId;
        }

        public CreatureDepawnPacket(CreatureNetworkData cnd) 
            : this(creatureId: cnd.networkedId
                  ) {
            
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;

            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryRemove(creatureId, out var cnd)) return;
                cnd.DespawnLocally();
                ClientSync.PrintAreaStuff("Creature 1");
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var ampServer = ModManager.serverInstance;
            if(!ampServer.creatures.TryGetValue(creatureId, out var cnd)) return true;

            lock(cnd) {
                if(client != ClientData.SERVER) {
                    if(!ampServer.creature_owner.TryGetValue(creatureId, out int owner)) return true;
                    if(owner != client.ClientId) {
                        server.SendTo(client, new CreatureOwnerPacket(creatureId, false, cnd.staticOwner, cnd.poseOwnerRevision));
                        return true;
                    }
                }
                if(!ampServer.creatures.TryRemove(creatureId, out _)) return true;
                ampServer.creature_owner.TryRemove(creatureId, out _);
            }

            Log.Debug(Defines.SERVER, $"{client.ClientName} has despawned creature {cnd.creatureType} ({cnd.networkedId})");
            server.SendToAll(this);
            ServerEvents.InvokeOnCreatureDespawned(cnd, client);
            return true;
        }
    }
}
