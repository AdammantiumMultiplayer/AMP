using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class FocusGravitySync {
        internal const string FloatingStatusId = "FloatingNoForce";
        internal static readonly bool Available = typeof(Creature).Assembly.GetType("ThunderRoad.Skill.Spell.SkillFocusChargeGravity") != null;

        private CastHook left;
        private CastHook right;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Track(SpellCaster caster) {
            if(!(caster?.spellInstance is SpellCastGravity spell)) return;
            if(caster.side == Side.Left) Track(ref left, spell);
            else Track(ref right, spell);
        }

        private static void Track(ref CastHook hook, SpellCastGravity spell) {
            if(hook?.Spell == spell) return;
            hook?.Detach();
            hook = new CastHook(spell);
        }

        internal void Detach() {
            left?.Detach();
            right?.Detach();
            left = right = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Apply(Creature target, Creature caster, FocusGravityPushPacket packet) {
            if(target == null || !target.initialized || target.isPlayer || target.isKilled ||
               target.brain == null || target.ragdoll?.forcePhysic == null || StatusManager.Instance == null ||
               target.TryGetModule<SpellHandlerGravity>(out _)) return;
            var status = Catalog.GetData<StatusData>(FloatingStatusId, false) as StatusDataFloating;
            var gravity = Catalog.GetData<SpellCastGravity>("Gravity", false);
            if(status == null || gravity == null || !(gravity.pushStatusDuration > 0f && gravity.pushStatusDuration <= 10f)) return;

            var source = (packet.casterId, packet.avatarGeneration, packet.side);
            target.lastInteractionTime = Time.time;
            if(caster != null) target.lastInteractionCreature = caster;

            bool imbued = gravity.imbueStatusEffect != null && target.HasStatus(gravity.imbueStatusEffect);
            target.ragdoll.forcePhysic.Add(source);
            try {
                target.Inflict(status, source, gravity.pushStatusDuration);
                target.TryPush(Creature.PushType.Magic, packet.velocity, packet.pushLevel);
                ApplyRagdollForce(target, packet, gravity, imbued);
            } finally {
                target.ragdoll.forcePhysic.Remove(source);
            }
        }

        private static void ApplyRagdollForce(Creature target, FocusGravityPushPacket packet, SpellCastGravity gravity, bool imbued) {
            float force = packet.force * (imbued ? gravity.pushStatusForce : 1f);
            foreach(string name in packet.hitParts) {
                var part = target.ragdoll.GetPartByName(name);
                Rigidbody body = part?.physicBody?.rigidBody;
                if(body == null || body.isKinematic) continue;
                if(gravity.pushUseExplosionForce) {
                    body.AddExplosionForce(force, packet.origin, 0f, gravity.pushExplosionUpwardModifier, gravity.pushForceMode);
                } else {
                    body.AddForce(packet.velocity.normalized * force, gravity.pushForceMode);
                }
            }
        }

        private sealed class CastHook {
            internal SpellCastGravity Spell { get; }
            private bool dualPush;
            private readonly Dictionary<int, (Creature target, HashSet<string> hitParts)> targets =
                new Dictionary<int, (Creature, HashSet<string>)>();

            internal CastHook(SpellCastGravity spell) {
                Spell = spell;
                spell.OnDualPushEvent += MarkDualPush;
                spell.OnPushEvent += OnPush;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal void Detach() {
                Spell.OnDualPushEvent -= MarkDualPush;
                Spell.OnPushEvent -= OnPush;
            }

            private void MarkDualPush(SpellCastGravity spell, Vector3 velocity, Collider[] colliders, int count) {
                dualPush = true;
            }

            private void OnPush(SpellCastGravity spell, Vector3 velocity, Collider[] colliders, int count) {
                bool dual = dualPush;
                dualPush = false;
                // The native throw continues processing its overlaps after this event.
                try {
                    SendPush(spell, velocity, colliders, count, dual);
                } catch(Exception e) {
                    Log.Err(Defines.CLIENT, $"Couldn't sync Focus Push: {e}");
                }
            }

            private void SendPush(SpellCastGravity spell, Vector3 velocity, Collider[] colliders, int count, bool dual) {
                var sync = ModManager.clientSync;
                var player = sync?.syncData.myPlayerData;
                var caster = spell.spellCaster;
                if(ModManager.clientInstance?.allowTransmission != true || player == null || !player.HasAvatar(player.avatarGeneration) ||
                   player.creature == null || caster?.mana?.creature != player.creature || player.creature != Player.currentCreature ||
                   LevelInfo.IsLoading() || spell.id != "Gravity" || !spell.overcharged || spell.pushStatusEffect?.id != FloatingStatusId ||
                   spell.currentCharge <= spell.minChargeToPushCreature || caster.Orb == null ||
                   !FocusGravityPushPacket.IsValidVelocity(velocity)) return;

                Vector3 origin = caster.Orb.position;
                float radius = spell.halfSphereRadius * spell.GetModifier(Modifier.Range);
                float intensity = spell.GetModifier(Modifier.Intensity);
                if(dual) intensity *= spell.dualPushIntensityMultiplier;

                targets.Clear();
                // The game's overlap includes kinematic replicas even though its NPC push skips them.
                for(int i = 0; i < count; i++) {
                    Rigidbody body = colliders[i]?.attachedRigidbody;
                    if(body == null) continue;
                    var part = body.GetComponent<RagdollPart>();
                    Creature target = part != null ? part.ragdoll?.creature : body.GetComponent<Creature>();
                    if(target == null || !target.initialized || target.isPlayer || target.isKilled ||
                       target.ragdoll?.targetPart == null || target.TryGetModule<SpellHandlerGravity>(out _)) continue;
                    var data = target.GetComponent<NetworkCreature>()?.creatureNetworkData;
                    if(data == null || data.networkedId <= 0 || data.creature != target ||
                       sync.syncData.owningCreatures.Contains(data.networkedId) ||
                       !sync.syncData.creatures.TryGetValue(data.networkedId, out var tracked) || data != tracked) continue;

                    if(!targets.TryGetValue(data.networkedId, out var hit)) {
                        hit = (target, new HashSet<string>());
                        targets.Add(data.networkedId, hit);
                    }
                    if(part == null || hit.hitParts.Count >= FocusGravityPushPacket.MaxParts) continue;
                    var layer = GameManager.GetLayerName(body.gameObject.layer);
                    if(layer != LayerName.NPC && layer != LayerName.BodyLocomotion && layer != LayerName.PlayerLocomotion &&
                       FocusGravityPushPacket.IsValidPart(part.name)) hit.hitParts.Add(part.name);
                }

                foreach(var hit in targets) {
                    float distance = Vector3.Distance(origin, hit.Value.target.ragdoll.targetPart.transform.position);
                    float level = Mathf.Lerp(spell.pushLevel.x, spell.pushLevel.y, Mathf.InverseLerp(radius, 0f, distance)) -
                        (dual ? spell.dualPushLevelReduction : 0f) + Mathf.Max(intensity - 1f, 0f);
                    new FocusGravityPushPacket {
                        targetId = hit.Key,
                        avatarGeneration = player.avatarGeneration,
                        side = caster.side,
                        origin = origin,
                        velocity = velocity,
                        force = Mathf.Clamp(spell.pushMaxForce * spell.currentCharge * intensity, 0f, FocusGravityPushPacket.MaxForce),
                        pushLevel = Mathf.Clamp(Mathf.RoundToInt(level), 0, FocusGravityPushPacket.MaxPushLevel),
                        hitParts = hit.Value.hitParts.ToArray()
                    }.SendToServerReliable();
                }
            }
        }
    }
}

