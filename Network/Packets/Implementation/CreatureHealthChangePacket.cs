using AMP.Data;
using AMP.Events;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;

namespace AMP.Network.Packets.Implementation {
    public enum NpcDamageSource : byte {
        TargetOwner,
        Player,
        Item,
        Creature
    }

    [PacketDefinition((byte) PacketType.CREATURE_HEALTH_CHANGE)]
    public class CreatureHealthChangePacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public float change;
        [SyncedVar] public int sequence;
        [SyncedVar] public NpcDamageSource source;
        [SyncedVar] public int sourceId;
        [SyncedVar] public bool forceDeath;

        public CreatureHealthChangePacket() { }

        public CreatureHealthChangePacket(int creatureId, float change) {
            this.creatureId = creatureId;
            this.change     = change;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.creatures.TryGetValue(creatureId, out var npc) || float.IsNaN(change) ||
               float.IsInfinity(change) || (change == 0f && !forceDeath)) return true;
            lock(npc) {
                if(!session.creature_owner.TryGetValue(creatureId, out int owner) ||
                   !CanReport(session, client.ClientId, owner) ||
                   !npc.TryAcceptHealthSequence(client.ClientId, sequence)) return true;

                // Acknowledge late reports too, so every peer gets the current health.
                if(npc.health <= 0f) {
                    server.SendReliableTo(client, new CreatureHealthSetPacket(npc));
                    return true;
                }

                float previous = npc.health;
                float next = forceDeath ? 0f : Math.Min(previous + change, npc.maxHealth);
                bool killed = npc.Apply(new CreatureHealthSetPacket(creatureId, next));
                if(next < previous) {
                    npc.lastDamager = client;
                    ServerEvents.InvokeOnCreatureDamaged(npc, Math.Max(0f, next) - previous, client);
                    Log.Debug(Defines.SERVER, $"NPC {creatureId} hit {sequence} from {client.ClientName} ({source} {sourceId}): HP {previous} -> {Math.Max(0f, next)}.");
                }
                if(killed) ServerEvents.InvokeOnCreatureKilled(npc, client);

                if(owner != client.ClientId && (forceDeath || Math.Abs(change) > npc.maxHealth * Config.REQUIRED_DAMAGE_FOR_CREATURE_TRANSFER))
                    session.UpdateCreatureOwner(npc, client);

                server.SendReliableToAll(new CreatureHealthSetPacket(npc));
            }
            return true;
        }

        private bool CanReport(AMP.Network.Server.Server session, int sender, int targetOwner) {
            switch(source) {
                case NpcDamageSource.TargetOwner:
                    return sourceId == creatureId && sender == targetOwner;
                case NpcDamageSource.Player:
                    return sourceId == sender;
                case NpcDamageSource.Item:
                    return session.item_owner.TryGetValue(sourceId, out int itemOwner) && itemOwner == sender;
                case NpcDamageSource.Creature:
                    return session.creature_owner.TryGetValue(sourceId, out int creatureOwner) && creatureOwner == sender;
                default:
                    return false;
            }
        }
    }
}
