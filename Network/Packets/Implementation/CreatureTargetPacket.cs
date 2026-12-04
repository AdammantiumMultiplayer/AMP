using AMP.Data;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CREATURE_TARGET)]
    public class CreatureTargetPacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public int targetId;
        [SyncedVar] public int avatarGeneration;

        public CreatureTargetPacket() { }

        internal CreatureTargetPacket(CreatureNetworkData npc) {
            creatureId = npc.networkedId;
            (targetId, avatarGeneration) = npc.combatTarget;
        }

        internal static (int id, int generation) Identify(SyncData sync, Creature target) {
            if(target == null || target.isKilled) return default;
            var player = target == Player.currentCreature ? sync.myPlayerData :
                target.GetComponent<NetworkPlayerCreature>()?.playerNetworkData;
            if(player != null)
                return player.creature == target && player.HasAvatar(player.avatarGeneration)
                    ? (player.clientId, player.avatarGeneration) : default;

            var npc = target.GetComponent<NetworkCreature>()?.creatureNetworkData;
            return npc?.networkedId > 0 ? (npc.networkedId, 0) : default;
        }

        internal static Creature Resolve(SyncData sync, (int id, int generation) target) {
            if(target.id <= 0) return null;
            Creature creature;
            if(target.generation > 0) {
                var player = sync.myPlayerData;
                if(player.clientId != target.id && !sync.players.TryGetValue(target.id, out player)) return null;
                if(!player.HasAvatar(target.generation) || player.isSpawning) return null;
                creature = player.creature;
            } else {
                if(!sync.creatures.TryGetValue(target.id, out var npc) || npc.isSpawning) return null;
                creature = npc.creature;
            }
            return creature != null && !creature.isKilled ? creature : null;
        }

        internal static string Describe(int id, int generation) {
            if(id == 0) return "none";
            return generation > 0 ? $"player {id} (avatar {generation})" : $"NPC {id}";
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryGetValue(creatureId, out var npc) ||
                   npc.clientsideId > 0 || npc.combatTarget == (targetId, avatarGeneration)) return;
                npc.combatTarget = (targetId, avatarGeneration);
                Log.Debug(Defines.CLIENT, $"NPC {creatureId} combat target: {Describe(targetId, avatarGeneration)}.");
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || targetId < 0 || avatarGeneration < 0 ||
               !session.creatures.TryGetValue(creatureId, out var npc)) return true;
            lock(npc) {
                if(!session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId ||
                   npc.combatTarget == (targetId, avatarGeneration)) return true;
                npc.combatTarget = (targetId, avatarGeneration);
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
