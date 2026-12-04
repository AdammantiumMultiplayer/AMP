using AMP.Network.Data.Sync;
using Netamite.Network.Packet;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_ARROW_SPAWN)]
    public class NpcArrowSpawnPacket : ItemSpawnPacket {
        public NpcArrowSpawnPacket() { }

        internal NpcArrowSpawnPacket(ItemNetworkData item) : base(item, null) { }
    }
}
