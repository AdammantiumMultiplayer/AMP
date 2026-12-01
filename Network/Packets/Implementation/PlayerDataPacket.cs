using AMP.Discord;
using AMP.GameInteraction;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.PLAYER_DATA)]
    public class PlayerDataPacket : AMPPacket {
        [SyncedVar]       public int     clientId;
        [SyncedVar]       public string  name;
        [SyncedVar]       public string  creatureId;
        [SyncedVar(true)] public float   height;
        [SyncedVar]       public Vector3 playerPos;
        [SyncedVar(true)] public float   playerRotY;
        [SyncedVar]       public string  uniqueId;
        [SyncedVar]       public int     avatarGeneration;

        public PlayerDataPacket() { }

        public PlayerDataPacket(int clientId, string name, string creatureId, float height, Vector3 playerPos, float playerRotY, string uniqueId) {
            this.clientId   = clientId;
            this.name       = name;
            this.creatureId = creatureId;
            this.height     = height;
            this.playerPos  = playerPos;
            this.playerRotY = playerRotY;
            this.uniqueId   = uniqueId;
        }

        public PlayerDataPacket(PlayerNetworkData pnd) 
            : this( clientId:   pnd.clientId
                  , name:       pnd.name
                  , creatureId: pnd.creatureId
                  , height:     pnd.height
                  , playerPos:  pnd.position
                  , playerRotY: pnd.rotationY
                  , uniqueId:   ""
                  ) {
            avatarGeneration = pnd.avatarGeneration;
        }
        
        public PlayerDataPacket(PlayerNetworkData pnd, string uniqueId)
            : this(clientId: pnd.clientId
                  , name: pnd.name
                  , creatureId: pnd.creatureId
                  , height: pnd.height
                  , playerPos: pnd.position
                  , playerRotY: pnd.rotationY
                  , uniqueId: uniqueId
                  ) {
            avatarGeneration = pnd.avatarGeneration;
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(clientId <= 0) return false;
            if(clientId == client.ClientId) {
                #if DEBUG_SELF
                playerPos += Vector3.right * 2;
                #else
                return true;
                #endif
            }

            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync) return;
                PlayerNetworkData pnd = sync.syncData.players.GetOrAdd(clientId, _ => new PlayerNetworkData());
                if(!pnd.Apply(this, remote: true)) return;
                DiscordIntegration.Instance.UpdateActivity(); // The Discord SDK isn't thread safe, its callbacks run on the main thread
                UI.IngameModUI.currentUI?.RefreshPage();
            });
            
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            name = Regex.Replace(client.ClientName, @"[^\u0000-\u007F]+", string.Empty);
            clientId = client.ClientId;
            var player = client.player;
            lock(player) {
                if(!player.Apply(this)) return true;
                if(client.IsBanned()) {
                    client.Kick("You are banned from this server.");
                    return true;
                }

                #if DEBUG_SELF
                server.SendToAll(new PlayerDataPacket(player));
                #else
                server.SendToAllExcept(new PlayerDataPacket(player), client.ClientId);
                #endif
            }
            return true;
        }
    }
}
