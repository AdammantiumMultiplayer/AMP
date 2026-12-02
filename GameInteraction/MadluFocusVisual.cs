using System.Runtime.CompilerServices;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;
using FocusKind = AMP.Network.Packets.Implementation.MadluFocusPacket.FocusKind;

namespace AMP.GameInteraction {
    internal static class MadluContent {
        internal static readonly bool Available = typeof(Item).Assembly.GetType("ThunderRoad.GrappleStaff") != null &&
            typeof(Item).Assembly.GetType("ThunderRoad.LightningStriker") != null &&
            typeof(Item).Assembly.GetType("ThunderRoad.Skill.Spell.SkillFocusChargeFire") != null;
    }

    internal sealed class MadluFocusVisual {
        private SpellCastCharge spell;
        private Transform orb;
        private EffectInstance orbEffect;
        private Gradient originalBoltColor;
        private FocusKind current;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Update(SpellCaster caster, FocusKind desired) {
            var active = caster?.spellInstance as SpellCastCharge;
            if(caster?.isFiring != true ||
               (desired == FocusKind.Fire && active?.id != "Fire") ||
               (desired == FocusKind.Gravity && active?.id != "Gravity") ||
               (desired == FocusKind.Lightning && active?.id != "Lightning")) desired = FocusKind.None;
            if(active == spell && desired == current && caster?.Orb == orb) return;
            Clear();
            if(desired == FocusKind.None || active == null || caster.Orb == null) return;

            current = desired;
            spell = active;
            orb = caster.Orb;
            string effectId;
            if(desired == FocusKind.Lightning) {
                var skill = Catalog.GetData<SkillData>("FocusCharge", false) as SkillFocusChargeLightning;
                effectId = skill?.overchargeOrbEffectId;
                if(spell is SpellCastLightning lightning && skill?.boltColor != null) {
                    originalBoltColor = lightning.boltColorOverride;
                    lightning.boltColorOverride = skill.boltColor;
                }
            } else if(desired == FocusKind.Gravity) {
                effectId = (Catalog.GetData<SkillData>("FocusPush", false) as SkillFocusChargeGravity)?.overchargeOrbEffectId;
            } else {
                effectId = (Catalog.GetData<SkillData>("FocusFire", false) as SkillFocusChargeFire)?.overchargeOrbEffectId;
            }
            if(string.IsNullOrEmpty(effectId)) return;
            orbEffect = Catalog.GetData<EffectData>(effectId, false)?.Spawn(orb);
            orbEffect?.Play();
        }

        internal void Clear() {
            orbEffect?.End();
            orbEffect = null;
            orb = null;
            if(current == FocusKind.Lightning && spell is SpellCastLightning lightning)
                lightning.boltColorOverride = originalBoltColor;
            originalBoltColor = null;
            spell = null;
            current = FocusKind.None;
        }
    }
}
