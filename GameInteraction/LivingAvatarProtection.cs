using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class LivingAvatarProtection {
        private readonly Dictionary<RagdollPart, ProtectedPart> parts = new Dictionary<RagdollPart, ProtectedPart>();
        private FloatHandler heatGain;

        internal void Apply(Creature creature) {
            var currentHeatGain = Burning.GetHeatGainHandler(creature);
            if(heatGain != currentHeatGain) {
                heatGain?.Remove(this);
                heatGain = currentHeatGain;
                heatGain.Add(this, 0f);
                creature.SetVariable(StatusDataBurning.Heat, 0f);
            }

            foreach(var part in creature.ragdoll.parts) {
                if(part == null) continue;
                if(!parts.TryGetValue(part, out var protection)) {
                    protection = new ProtectedPart(part);
                    parts.Add(part, protection);
                    part.sliceBlocked.Add(this, true);
                }
                protection.Apply(part);
            }
        }

        internal void ClearBurning(Creature creature) {
            if(heatGain == null || creature == null) return;
            var statuses = StatusManager.Instance;
            if(statuses == null || !statuses.statuses.TryGetValue(creature, out var active)) return;

            bool burning = false;
            foreach(var status in active.Values) {
                if(status is Burning) {
                    burning = true;
                    break;
                }
            }
            if(burning) statuses.ClearByType<Burning>(creature);
        }

        internal void Release() {
            heatGain?.Remove(this);
            heatGain = null;

            foreach(var entry in parts) {
                if(entry.Key == null) continue;
                entry.Key.sliceBlocked.Remove(this);
                entry.Value.Restore(entry.Key);
            }
            parts.Clear();
        }

        private sealed class ProtectedPart {
            private readonly bool sliceAllowed;
            private readonly bool ripBreak;
            private CharacterJoint joint;
            private float breakForce;
            private float breakTorque;

            internal ProtectedPart(RagdollPart part) {
                sliceAllowed = part.sliceAllowed;
                ripBreak = part.ripBreak;
            }

            internal void Apply(RagdollPart part) {
                part.sliceAllowed = false;
                part.ripBreak = false;
                var currentJoint = part.characterJoint;
                if(currentJoint == null) return;
                if(currentJoint != joint) {
                    joint = currentJoint;
                    breakForce = joint.breakForce;
                    breakTorque = joint.breakTorque;
                }
                joint.breakForce = Mathf.Infinity;
                joint.breakTorque = Mathf.Infinity;
            }

            internal void Restore(RagdollPart part) {
                part.sliceAllowed = sliceAllowed;
                part.ripBreak = ripBreak;
                if(joint == null || part.characterJoint != joint) return;
                joint.breakForce = breakForce;
                joint.breakTorque = breakTorque;
            }
        }
    }
}
