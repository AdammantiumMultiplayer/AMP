using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_PLAY_ANIMATION)]
    public class CreatureAnimationPacket : AMPPacket {
        [SyncedVar] public int    creatureId;
        [SyncedVar] public string stanceId;
        [SyncedVar] public string attackId;
        [SyncedVar] public float  speedMultiplier;
        [SyncedVar(true)] public float rotationY;
        [SyncedVar] public int targetId;
        [SyncedVar] public int avatarGeneration;

        public CreatureAnimationPacket() { }

        internal CreatureAnimationPacket(int creatureId, string stanceId, string attackId, float speedMultiplier,
            float rotationY, (int id, int generation) target) {
            this.creatureId      = creatureId;
            this.stanceId        = stanceId;
            this.attackId        = attackId;
            this.speedMultiplier = speedMultiplier;
            this.rotationY = rotationY;
            (targetId, avatarGeneration) = target;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryGetValue(creatureId, out var npc) ||
                   npc.isSpawning || npc.clientsideId > 0 || npc.networkCreature == null) return;
                if(npc.networkCreature.PlayRemoteAttack(this))
                    Log.Debug(Defines.CLIENT, $"NPC {creatureId} melee {attackId} toward {CreatureTargetPacket.Describe(targetId, avatarGeneration)}.");
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || string.IsNullOrEmpty(attackId) || !(speedMultiplier > 0f) ||
               float.IsInfinity(speedMultiplier) || float.IsNaN(rotationY) || float.IsInfinity(rotationY) ||
               !session.creatures.TryGetValue(creatureId, out var npc)) return true;
            lock(npc) {
                if(session.creature_owner.TryGetValue(creatureId, out int owner) && owner == client.ClientId)
                    server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
