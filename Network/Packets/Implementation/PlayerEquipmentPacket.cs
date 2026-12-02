using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using System.Linq;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.PLAYER_EQUIPMENT)]
    public class PlayerEquipmentPacket : AMPPacket {
        [SyncedVar] public int      clientId;
        [SyncedVar] public Color[]  colors;
        [SyncedVar] public string[] equipment;
        [SyncedVar] public string ethnicGroup;
        [SyncedVar] public int avatarGeneration;

        public PlayerEquipmentPacket() { }

        public PlayerEquipmentPacket(int clientId, Color[] colors, string[] equipment, string ethnicGroup) {
            this.clientId  = clientId;
            this.colors    = colors;
            this.equipment = equipment;
            this.ethnicGroup = ethnicGroup ?? "";
        }

        public PlayerEquipmentPacket(PlayerNetworkData pnd)
            : this(clientId:  pnd.clientId
                  , colors:    pnd.colors
                  , equipment: pnd.equipment
                  , ethnicGroup: pnd.ethnicGroup
                  ) {
            avatarGeneration = pnd.avatarGeneration;
        }

        public override bool ProcessClient(NetamiteClient client) {
            #if !DEBUG_SELF
            if(clientId == client.ClientId) return true;
            #endif

            ModManager.clientSync?.QueueAvatarUpdate(clientId, avatarGeneration, pnd => {
                bool unchanged = pnd.creature != null && pnd.HasAppearance && colors != null &&
                    pnd.colors.SequenceEqual(colors) && pnd.equipment.SequenceEqual(equipment ?? Array.Empty<string>()) &&
                    pnd.ethnicGroup == ethnicGroup;
                if(!pnd.Apply(this) || pnd.isSpawning) return;
                if(pnd.creature == null) {
                    Spawner.TrySpawnPlayer(pnd);
                } else if(!unchanged) {
                    CreatureEquipment.Apply(pnd);
                }
            });
            
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var player = client.player;
            lock(player) {
                if(!player.HasAvatar(avatarGeneration) || !player.Apply(this)) return true;

            #if DEBUG_SELF
            // Just for debug to see yourself
                server.SendToAll(new PlayerEquipmentPacket(player));
            #else
                server.SendToAllExcept(new PlayerEquipmentPacket(player), client.ClientId);
            #endif
            }
            return true;
        }
    }
}
