using AMP.Network.Data.Sync;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_SPELL_PROJECTILE_SPAWN)]
    public class NpcSpellProjectileSpawnPacket : ItemSpawnPacket {
        [SyncedVar] public int casterId;
        [SyncedVar] public Vector3 impulse;

        public NpcSpellProjectileSpawnPacket() { }

        internal NpcSpellProjectileSpawnPacket(ItemNetworkData item) : base(item, null) {
            casterId = item.npcSpellCasterId;
            impulse = item.npcSpellProjectileImpulse;
        }
    }
}
