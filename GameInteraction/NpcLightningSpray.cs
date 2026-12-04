using System;
using System.Runtime.CompilerServices;
using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using HarmonyLib;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal static class NpcLightningSpray {
        [ThreadStatic] private static SpellCastLightning activeSpray;
        internal static bool Available { get; private set; }

        internal static void Initialize() {
            try {
                Install();
                Available = true;
            } catch(Exception e) {
                Log.Err(Defines.AMP, $"Could not install NPC lightning sync. {e}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Install() {
            var harmony = new Harmony("amp.npc-lightning-spray");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellCastLightning), nameof(SpellCastLightning.OnSprayLoop)),
                prefix: new HarmonyMethod(typeof(NpcLightningSpray), nameof(BeforeSpray)),
                finalizer: new HarmonyMethod(typeof(NpcLightningSpray), nameof(AfterSpray)));
            var bolt = AccessTools.DeclaredMethod(typeof(SpellCastLightning), nameof(SpellCastLightning.PlayBolt),
                new[] { typeof(EffectData), typeof(Transform), typeof(Transform), typeof(Vector3?), typeof(Vector3?), typeof(Gradient) });
            harmony.Patch(bolt, postfix: new HarmonyMethod(typeof(NpcLightningSpray), nameof(AfterBolt)));
        }

        private static bool BeforeSpray(SpellCastLightning __instance, EffectInstance ___boltLoopEffectInstance,
            out SpellCastLightning __state) {
            __state = activeSpray;
            activeSpray = null;
            if(!Available || ModManager.clientSync == null) return true;

            var npc = GetNpc(__instance);
            if(npc == null) return true;
            if(npc.IsSending()) {
                if(ModManager.clientInstance?.allowTransmission == true) activeSpray = __instance;
                return true;
            }

            // Preserve the hand effect without running a second hit search.
            float elapsed = Time.unscaledTime - npc.GetLastLightningBoltTime(__instance.spellCaster.side);
            float intensity = Mathf.InverseLerp(__instance.boltLoopFadoutDelay, 0f, elapsed) * __instance.currentCharge;
            ___boltLoopEffectInstance?.SetIntensity(intensity);
            return false;
        }

        private static void AfterSpray(SpellCastLightning __state) {
            activeSpray = __state;
        }

        private static void AfterBolt(EffectData effect, Transform source, Transform target,
            Vector3? sourcePos, Vector3? targetPos) {
            var spell = activeSpray;
            if(spell == null || effect == null || !ReferenceEquals(effect, spell.boltEffectData)) return;
            var sync = ModManager.clientSync;
            var npc = GetNpc(spell);
            if(sync == null || npc == null || !npc.IsSending()) return;

            Vector3? from = sourcePos ?? (source != null ? source.position : (Vector3?)null);
            Vector3? to = targetPos ?? (target != null ? target.position : (Vector3?)null);
            if(!from.HasValue || !to.HasValue) return;
            var packet = new NpcLightningBoltPacket {
                creatureId = npc.creatureNetworkData.networkedId,
                hand = spell.spellCaster.side,
                spellId = spell.id,
                sequence = ++sync.syncData.npcLightningBoltSequence,
                origin = from.Value,
                hit = to.Value
            };
            packet.SendToServerReliable();
            packet.LogBolt();
        }

        internal static int GetDamageSource(CollisionInstance collision) {
            if(activeSpray == null || collision?.damageStruct.damageType != DamageType.Lightning ||
               !ReferenceEquals(activeSpray.spellCaster, collision.casterHand)) return 0;
            var npc = GetNpc(activeSpray);
            return npc != null && npc.IsSending() ? npc.creatureNetworkData.networkedId : 0;
        }

        private static NetworkCreature GetNpc(SpellCastLightning spell) {
            var creature = spell.spellCaster?.mana?.creature;
            if(creature == null || creature.isPlayer) return null;
            var npc = creature.GetComponent<NetworkCreature>();
            return npc != null && !(npc is NetworkPlayerCreature) && npc.creatureNetworkData?.networkedId > 0 ? npc : null;
        }
    }
}
