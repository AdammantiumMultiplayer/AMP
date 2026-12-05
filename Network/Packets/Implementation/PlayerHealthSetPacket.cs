using AMP.Events;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.PLAYER_HEALTH_SET)]
    public class PlayerHealthSetPacket : AMPPacket {
        [SyncedVar] public int   playerId;
        [SyncedVar] public float health;
        [SyncedVar] public int   avatarGeneration;

        public PlayerHealthSetPacket() { }

        public PlayerHealthSetPacket(int playerId, float health) {
            this.playerId = playerId;
            this.health   = health;
        }

        public PlayerHealthSetPacket(PlayerNetworkData pnd) 
            : this( playerId: pnd.clientId
                  , health:   pnd.health
                  ){
            avatarGeneration = pnd.avatarGeneration;
        }

        public override bool ProcessClient(NetamiteClient client) {
            ModManager.clientSync?.QueueAvatarUpdate(playerId, avatarGeneration, pnd => {
                bool wasDead = pnd.health <= 0f;
                pnd.Apply(this);
                if(wasDead != (pnd.health <= 0f)) pnd.networkCreature?.RefreshLivingProtection();
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var player = client.player;
            lock(player) {
                if(!player.HasAvatar(avatarGeneration)) return true;
                if(player.Apply(this)) ServerEvents.InvokeOnPlayerKilled(client, player.lastDamager);

            #if DEBUG_SELF
            // Just for debug to see yourself
                server.SendToAll(new PlayerHealthSetPacket(player));
            #else
                server.SendToAllExcept(new PlayerHealthSetPacket(player), client.ClientId);
            #endif
            }
            return true;
        }
    }
}
