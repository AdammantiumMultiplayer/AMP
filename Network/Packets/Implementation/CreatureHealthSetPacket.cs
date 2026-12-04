using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_HEALTH_SET)]
    public class CreatureHealthSetPacket : AMPPacket {
        [SyncedVar] public int   creatureId;
        [SyncedVar] public float health;

        public CreatureHealthSetPacket() { }

        public CreatureHealthSetPacket(int creatureId, float health) {
            this.creatureId = creatureId;
            this.health     = health;
            if(this.health <= 0) this.health = -1;
        }

        public CreatureHealthSetPacket(CreatureNetworkData cnd)
            : this( creatureId: cnd.networkedId
                  , health:     cnd.health
                  ) {

        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryGetValue(creatureId, out var npc)) return;
                npc.Apply(this);
                npc.ApplyHealthToCreature();
            });
            return true;
        }
    }
}
