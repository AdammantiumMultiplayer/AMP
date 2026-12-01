using AMP.Network.Data.Sync;
using Netamite.Network.Packet;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.FIRE_STAFF_PROJECTILE_SPAWN)]
    public class FireStaffProjectileSpawnPacket : ItemSpawnPacket {
        public FireStaffProjectileSpawnPacket() { }

        internal FireStaffProjectileSpawnPacket(ItemNetworkData item, ItemMagicProjectile projectile) : base(item, projectile) { }
    }
}
