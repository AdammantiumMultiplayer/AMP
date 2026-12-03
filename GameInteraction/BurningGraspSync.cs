using AMP.Extension;
using AMP.Network.Client;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using System.Reflection;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class BurningGraspSync {
        private const string BurningId = "Burning";
        private static readonly FieldInfo gripDamageTime = typeof(SpellCastCharge)
            .GetField("lastGripCastTime", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly HandSync left = new HandSync(Side.Left);
        private readonly HandSync right = new HandSync(Side.Right);
        private ClientSync session;
        private int generation;

        internal void Update(Creature creature) {
            var sync = GetLocalSession(creature, out var avatar);
            if(sync == null) {
                Reset();
                return;
            }

            SetSession(sync, avatar.avatarGeneration);
            left.Update(sync, generation, creature.handLeft);
            right.Update(sync, generation, creature.handRight);
        }

        internal void Reset() {
            SetSession(null, 0);
        }

        private void SetSession(ClientSync sync, int avatarGeneration) {
            if(session == sync && generation == avatarGeneration) return;
            session = sync;
            generation = avatarGeneration;
            left.Reset();
            right.Reset();
        }

        private static ClientSync GetLocalSession(Creature creature, out PlayerNetworkData avatar) {
            var sync = ModManager.clientSync;
            avatar = sync?.syncData.myPlayerData;
            if(gripDamageTime == null || ModManager.clientInstance?.allowTransmission != true || avatar == null ||
               creature == null || creature != Player.currentCreature || avatar.creature != creature ||
               !avatar.HasAvatar(avatar.avatarGeneration) || LevelInfo.IsLoading()) return null;
            return sync;
        }

        private static bool IsRemoteTarget(ClientSync sync, CreatureNetworkData target) =>
            target != null && target.networkedId > 0 && target.creature != null && target.creature.initialized &&
            !target.creature.isPlayer && !target.creature.isKilled && !target.awaitingDespawn && !target.isSpawning &&
            !sync.syncData.owningCreatures.Contains(target.networkedId) &&
            sync.syncData.creatures.TryGetValue(target.networkedId, out var tracked) && tracked == target;

        private static bool TryGetActiveGrasp(RagdollHand hand, out SpellCastProjectile spell, out RagdollPart part) {
            spell = hand?.caster?.spellInstance as SpellCastProjectile;
            part = null;
            if(spell == null || spell.id != "Fire" || !spell.allowGripCast || !spell.isGripCasting ||
               hand.playerHand?.controlHand?.castPressed != true ||
               !(hand.grabbedHandle is HandleRagdoll handle) || handle.wasTkGrabbed) return false;
            part = handle.ragdollPart;
            return part != null && part.ragdoll?.creature != null;
        }

        internal static bool HandleReplicaDamage(CreatureNetworkData target, CollisionInstance hit) {
            if(!hit.damageStruct.active || hit.casterHand != null || hit.sourceColliderGroup != null) return false;
            var type = hit.damageStruct.damageType;
            if(type != DamageType.Fire && type != DamageType.Energy) return false;
            var sync = ModManager.clientSync;
            if(sync == null || !IsRemoteTarget(sync, target)) return false;

            if(type == DamageType.Fire && hit.damageStruct.isStatus) {
                // Burn ticks on a replica can kill before the owner sends its health update.
                hit.damageStruct.damage = 0f;
                return true;
            }

            if(type != DamageType.Energy || hit.damageStruct.isStatus || !hit.incomplete ||
               !BurningGraspPacket.IsValidAmount(hit.damageStruct.damage) ||
               hit.damageStruct.damage <= 0f) return false;

            var player = NetworkLocalPlayer.Instance;
            var source = Player.currentCreature;
            if(player == null || GetLocalSession(source, out var avatar) != sync) return false;
            var relay = player.burningGrasp;
            relay.SetSession(sync, avatar.avatarGeneration);
            if(!relay.left.RelayDamage(source.handLeft, target, hit, relay.generation) &&
               !relay.right.RelayDamage(source.handRight, target, hit, relay.generation)) return false;

            hit.damageStruct.damage = 0f;
            return true;
        }

        internal static void Apply(Creature creature, BurningGraspPacket packet) {
            if(creature == null || !creature.initialized || creature.isKilled || creature.isPlayer) return;
            if(packet.damage > 0f) creature.Damage(packet.damage);
            if(packet.heat > 0f && creature.brain != null && creature.brain.instance != null && creature.ragdoll != null &&
               StatusManager.Instance != null && Catalog.GetData<StatusData>(BurningId, false) is StatusDataBurning burning) {
                var source = (packet.casterId, packet.avatarGeneration, packet.side);
                creature.Inflict(burning, source, float.PositiveInfinity, packet.heat);
            }
        }

        private sealed class HandSync {
            private const float HeatInterval = 0.2f;
            private readonly Side side;
            private CreatureNetworkData target;
            private SpellCastProjectile heatSpell;
            private float heat;
            private float elapsed;
            private SpellCastProjectile damageSpell;
            private float damageTime;

            internal HandSync(Side side) => this.side = side;

            internal void Reset() {
                ClearHeat();
                damageSpell = null;
                damageTime = 0f;
            }

            private void ClearHeat() {
                target = null;
                heatSpell = null;
                heat = elapsed = 0f;
            }

            internal void Update(ClientSync sync, int avatarGeneration, RagdollHand hand) {
                CreatureNetworkData current = null;
                if(TryGetActiveGrasp(hand, out var spell, out var part) && !part.isSliced &&
                   spell.gripCastStatusEffect is StatusDataBurning && spell.gripCastStatusEffect.id == BurningId) {
                    var creature = part.ragdoll.creature;
                    var data = creature.GetComponent<NetworkCreature>()?.creatureNetworkData;
                    if(IsRemoteTarget(sync, data) && data.creature == creature) current = data;
                }

                if(target != null && (current != target || heatSpell != spell)) FlushHeat(sync, avatarGeneration);
                if(current == null) return;
                target = current;
                heatSpell = spell;
                float delta = Time.unscaledDeltaTime;
                heat += spell.gripCastHeatTransfer * delta;
                elapsed += delta;
                if(elapsed >= HeatInterval) FlushHeat(sync, avatarGeneration);
            }

            private void FlushHeat(ClientSync sync, int avatarGeneration) {
                if(heat > 0f && BurningGraspPacket.IsValidAmount(heat) && IsRemoteTarget(sync, target)) {
                    new BurningGraspPacket {
                        targetId = target.networkedId,
                        avatarGeneration = avatarGeneration,
                        side = side,
                        heat = heat
                    }.SendToServerReliable();
                }
                ClearHeat();
            }

            internal bool RelayDamage(RagdollHand hand, CreatureNetworkData target, CollisionInstance hit, int avatarGeneration) {
                if(!TryGetActiveGrasp(hand, out var spell, out var part) ||
                   part.ragdoll.creature != target.creature || spell.gripCastDamageAmount != hit.damageStruct.baseDamage) return false;

                // The native spell records this frame immediately before calling Creature.Damage.
                float tick = (float)gripDamageTime.GetValue(spell);
                if(tick != Time.unscaledTime || (damageSpell == spell && damageTime == tick)) return false;
                damageSpell = spell;
                damageTime = tick;
                new BurningGraspPacket {
                    targetId = target.networkedId,
                    avatarGeneration = avatarGeneration,
                    side = side,
                    damage = hit.damageStruct.damage
                }.SendToServerReliable();
                return true;
            }
        }
    }
}
