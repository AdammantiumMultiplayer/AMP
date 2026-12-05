using AMP.Extension;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal static class NpcGravityThrowSync {
        private static readonly ConditionalWeakTable<SpellCastGravity, object> watchedSpells =
            new ConditionalWeakTable<SpellCastGravity, object>();
        private static readonly object subscribed = new object();

        internal static void Watch(NetworkCreature npc, Side side) {
            if(npc is NetworkPlayerCreature || !npc.IsSending() ||
               !(npc.creature.mana?.GetCaster(side)?.spellInstance is SpellCastGravity spell)) return;
            watchedSpells.GetValue(spell, Subscribe);
        }

        private static object Subscribe(SpellCastGravity spell) {
            spell.OnPushEvent += ReportPush;
            return subscribed;
        }

        private static void ReportPush(SpellCastGravity spell, Vector3 direction, Collider[] contacts, int count) {
            var sync = ModManager.clientSync;
            var client = ModManager.clientInstance;
            if(sync == null || client?.allowTransmission != true || direction.sqrMagnitude == 0f ||
               spell.currentCharge <= 0f || spell.pushForceOnPlayer <= 0f) return;
            var caster = spell.spellCaster?.mana?.creature;
            var npc = caster != null && !caster.isPlayer ? caster.GetComponent<NetworkCreature>() : null;
            if(npc == null || npc is NetworkPlayerCreature || !npc.IsSending() ||
               npc.creatureNetworkData.networkedId <= 0) return;

            // The native push applies a velocity change for each overlapping avatar collider.
            var hits = new Dictionary<PlayerNetworkData, int>();
            for(int i = 0; i < count; i++) {
                var body = contacts[i]?.attachedRigidbody;
                if(body == null || !body.TryGetComponent<RagdollPart>(out var part)) continue;
                var creature = part.ragdoll?.creature;
                if(creature == null || creature.isPlayer || creature.isKilled) continue;
                var remote = creature.GetComponent<NetworkPlayerCreature>();
                var target = remote != null ? remote.playerNetworkData : null;
                if(target == null || target.creature != creature || target.clientId == client.netclient.ClientId ||
                   target.health <= 0f || !target.HasAvatar(target.avatarGeneration)) continue;
                hits.TryGetValue(target, out int previous);
                hits[target] = previous + 1;
            }

            if(hits.Count == 0) return;
            Vector3 perContact = Vector3.Slerp(direction, Vector3.up, spell.upwardsForceLerpOnPlayer).normalized *
                (spell.pushForceOnPlayer * spell.currentCharge);
            foreach(var hit in hits) {
                var packet = new NpcGravityPlayerPushPacket {
                    creatureId = npc.creatureNetworkData.networkedId,
                    playerId = hit.Key.clientId,
                    avatarGeneration = hit.Key.avatarGeneration,
                    velocityChange = perContact * hit.Value
                };
                packet.SendToServerReliable();
                packet.LogPush("sent");
            }
        }
    }
}
