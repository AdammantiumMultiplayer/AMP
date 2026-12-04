using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_FIREBALL_SPAWN)]
    public class NpcFireballSpawnPacket : ItemSpawnPacket {
        [SyncedVar] public int casterId;

        public NpcFireballSpawnPacket() { }

        internal NpcFireballSpawnPacket(ItemNetworkData item, ItemMagicProjectile projectile) : base(item, projectile) {
            casterId = item.npcFireballCasterId;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(!client.greeted || itemId != 0 || clientsideId <= 0 || casterId <= 0 ||
               !isMagicProjectile || type != NpcFireball.SpellId ||
               !ModManager.serverInstance.creature_owner.TryGetValue(casterId, out int owner) ||
               owner != client.ClientId) return true;

            return base.ProcessServer(server, client);
        }
    }
}
