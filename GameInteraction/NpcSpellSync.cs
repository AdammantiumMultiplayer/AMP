using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class NpcSpellSync {
        private readonly NetworkCreature npc;
        private readonly SpellCaster caster;
        private SpellCastCharge cast;
        private long castId;
        private float lastCharge;

        private SpellCastCharge visualSpell;
        private EffectInstance chargeEffect;
        private long shownCastId;
        private bool wasOwner;

        internal NpcSpellSync(NetworkCreature npc, SpellCaster caster) {
            this.npc = npc;
            this.caster = caster;
            wasOwner = npc.IsSending();
            caster.OnSpellCastStep += OnCastStep;
        }

        internal static bool Supports(SpellCastData spell) {
            return (spell is SpellCastProjectile || spell is SpellCastGravity) &&
                spell.aiCastType == SpellCastData.CastType.CastSimple;
        }

        internal static void ReadProjectile(ItemNetworkData data, ItemMagicProjectile projectile) {
            if(data.useFireStaffEffect || projectile == null || !Supports(projectile.imbueSpellCastCharge) ||
               projectile.guidance != GuidanceMode.NonGuided) return;
            var shooter = projectile.item?.lastHandler?.creature;
            if(shooter == null || shooter.isPlayer) return;
            var network = shooter.GetComponent<NetworkCreature>();
            if(network == null || network is NetworkPlayerCreature || !network.IsSending() ||
               network.creatureNetworkData.networkedId <= 0) return;

            data.npcSpellCasterId = network.creatureNetworkData.networkedId;
            // Native AI normalizes the throw vector before SpellCastProjectile multiplies it by speed.
            data.npcSpellProjectileImpulse = projectile.initialDirection * projectile.speed;
        }

        private bool CanSend() {
            return ModManager.clientInstance?.allowTransmission == true && npc.IsSending() &&
                npc.creatureNetworkData.networkedId > 0;
        }

        private void OnCastStep(SpellCastData spell, SpellCaster.CastStep step) {
            if(!CanSend() || !Supports(spell)) return;
            if(step == SpellCaster.CastStep.ChargeStart) {
                ClearCast();
                cast = (SpellCastCharge) spell;
                castId = System.Math.Max(castId + 1, NetworkData.GetDataTimestamp());
                lastCharge = 0f;
                cast.OnSpellThrowEvent += Release;
                Send(NpcSpellPhase.Charge, 0f, log: true);
            } else if(step == SpellCaster.CastStep.ChargeStop && cast == spell) {
                Send(NpcSpellPhase.Stop, 0f, log: true);
                ClearCast();
            }
        }

        internal void SendCharge() {
            if(cast == null || !CanSend()) return;
            float charge = cast.currentCharge;
            if(Mathf.Abs(charge - lastCharge) < 0.04f && (charge < 1f || lastCharge >= 1f)) return;
            lastCharge = charge;
            Send(NpcSpellPhase.Charge, charge);
        }

        private void Release(SpellCastCharge spell, Vector3 velocity) {
            if(CanSend() && spell == cast) {
                Transform source = spell is SpellCastGravity ? caster.Orb : caster.magicSource;
                Send(NpcSpellPhase.Release, spell.currentCharge, source.position, velocity.normalized, log: true);
            }
            ClearCast();
        }

        private void Send(NpcSpellPhase phase, float charge, Vector3 position = default, Vector3 direction = default, bool log = false) {
            var packet = new NpcSpellCastPacket {
                creatureId = npc.creatureNetworkData.networkedId, hand = caster.side, castId = castId,
                spellId = cast.id, phase = phase, charge = Mathf.Clamp01(charge), position = position, direction = direction
            };
            packet.SendToServerReliable();
            if(log) LogPhase(packet);
        }

        internal void Show(NpcSpellCastPacket packet) {
            if(packet.phase == NpcSpellPhase.Charge) {
                if(shownCastId != packet.castId) {
                    StopVisual();
                    visualSpell = Catalog.GetData<SpellData>(packet.spellId, false) as SpellCastCharge;
                    shownCastId = packet.castId;
                    chargeEffect = visualSpell?.chargeEffectData?.Spawn(caster.magicSource);
                    chargeEffect?.Play();
                    LogPhase(packet);
                }
                if(chargeEffect != null) {
                    float threshold = visualSpell.ReadyThreshold;
                    float progress = packet.charge < threshold
                        ? Mathf.InverseLerp(0f, threshold, packet.charge) * 0.5f
                        : 0.5f + Mathf.InverseLerp(threshold, 1f, packet.charge) * 0.5f;
                    chargeEffect.SetIntensity(visualSpell.chargeEffectCurve?.Evaluate(progress) ?? packet.charge);
                }
                return;
            }

            if(packet.phase == NpcSpellPhase.Release) {
                var spell = visualSpell ?? Catalog.GetData<SpellData>(packet.spellId, false) as SpellCastCharge;
                Quaternion rotation = packet.direction.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(packet.direction) : caster.magicSource.rotation;
                var effect = spell?.throwEffectData?.Spawn(packet.position, rotation, null);
                if(spell is SpellCastGravity) effect?.SetTarget(npc.creature.centerEyes);
                effect?.Play();
            }
            StopVisual();
            LogPhase(packet);
        }

        internal void UpdateOwnership(bool owner) {
            if(wasOwner == owner) return;
            wasOwner = owner;
            bool stopLocalCast = !owner && caster.isFiring && Supports(caster.spellInstance);
            ClearCast();
            StopVisual();
            if(stopLocalCast) caster.Fire(false);
        }

        internal void Dispose() {
            caster.OnSpellCastStep -= OnCastStep;
            ClearCast();
            StopVisual();
        }

        internal void StopVisual() {
            chargeEffect?.End();
            chargeEffect = null;
            visualSpell = null;
            shownCastId = 0;
        }

        private void ClearCast() {
            if(cast == null) return;
            cast.OnSpellThrowEvent -= Release;
            cast = null;
        }

        private static void LogPhase(NpcSpellCastPacket packet) {
            Log.Debug(Defines.CLIENT, $"NPC {packet.creatureId} spell {packet.spellId} {packet.hand} {packet.phase} (cast {packet.castId}).");
        }
    }
}
