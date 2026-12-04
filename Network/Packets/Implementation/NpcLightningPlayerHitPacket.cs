using AMP.Network.Data;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_LIGHTNING_PLAYER_HIT)]
    public class NpcLightningPlayerHitPacket : PlayerHealthChangePacket {
        [SyncedVar] public int creatureId;

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || ClientId == client.ClientId || !(change < 0f) ||
               !NpcLightningBoltPacket.IsFinite(change) || !NpcLightningBoltPacket.IsFinite(pushbackForce) ||
               !session.creatures.ContainsKey(creatureId) ||
               !session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId) return true;
            doneByPlayer = false;
            return RelayToAvatar(server, client, 1f, applyPlayerPushback: false);
        }

        protected override void ApplyHit(Creature creature) {
            float previousHealth = creature.currentHealth;
            creature.Damage(-change, DamageType.Lightning);
            if(creature.currentHealth < previousHealth) creature.AddForce(pushbackForce, UnityEngine.ForceMode.Impulse);
        }
    }
}
