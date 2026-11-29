using AMP.Datatypes;
using AMP.Extension;
using AMP.Network.Data.Sync;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Client.NetworkComponents {
    internal partial class NetworkItem {
        private readonly HashSet<Damager> heldStabDamagers = new HashSet<Damager>();
        private readonly List<(Collider blade, Collider target)> heldStabIgnores = new List<(Collider, Collider)>();
        private ItemHeldStabPacket sentHeldStab;
        private ItemHeldStabPacket appliedHeldStab;
        private Ragdoll appliedStabTarget;
        private Ragdoll.State appliedStabTargetState;

        private void RegisterHeldStabEvents() {
            foreach(CollisionHandler handler in item.collisionHandlers) {
                if(handler == null || handler.damagers == null) continue;
                foreach(Damager damager in handler.damagers) {
                    if(damager == null || !heldStabDamagers.Add(damager)) continue;
                    damager.OnPenetrateEvent += OnHeldStab;
                    damager.OnUnpenetrateEvent += OnHeldStabEnded;
                }
            }
        }

        private void UnregisterHeldStabEvents() {
            foreach(Damager damager in heldStabDamagers) {
                if(damager == null) continue;
                damager.OnPenetrateEvent -= OnHeldStab;
                damager.OnUnpenetrateEvent -= OnHeldStabEnded;
            }
            heldStabDamagers.Clear();
            sentHeldStab = null;
            RestoreHeldStabCollisions();
        }

        private void OnHeldStab(Damager damager, CollisionInstance collision, EventTime time) {
            if(time == EventTime.OnEnd) SendHeldStab(collision);
        }

        private void OnHeldStabEnded(Damager damager, CollisionInstance collision, bool wentThrough, EventTime time) {
            if(time == EventTime.OnEnd) SendHeldStab();
        }

        internal void SendHeldStab(CollisionInstance contact = null) {
            var client = ModManager.clientInstance;
            if(!IsSending() || itemNetworkData.networkedId <= 0 || client?.netclient == null || !client.allowTransmission) return;

            ItemHeldStabPacket stab = null;
            Creature player = Player.currentCreature;
            if(item != null && player != null && item.mainHandler?.creature == player) {
                stab = ReadHeldStab(contact, client.netclient.ClientId);
                if(stab == null && item.isPenetrating) {
                    foreach(CollisionHandler handler in item.collisionHandlers) {
                        if(handler == null || handler.collisions == null) continue;
                        foreach(CollisionInstance collision in handler.collisions) {
                            stab = ReadHeldStab(collision, client.netclient.ClientId);
                            if(stab != null) break;
                        }
                        if(stab != null) break;
                    }
                }
            }

            if(stab == sentHeldStab) return;
            sentHeldStab = stab;
            (stab ?? new ItemHeldStabPacket(itemNetworkData.networkedId)).SendToServerReliable();
        }

        private ItemHeldStabPacket ReadHeldStab(CollisionInstance collision, int holderId) {
            if(!IsHeldPierceContact(collision)) return null;
            RagdollPart part = collision.damageStruct.hitRagdollPart;
            if(!SyncFunc.GetCreature(part.ragdoll?.creature, out ItemHolderType type, out int id) ||
               type != ItemHolderType.CREATURE || id <= 0) return null;

            Damager damager = collision.damageStruct.damager;
            ColliderGroup group = damager.isColliderOnly ? collision.sourceColliderGroup : damager.colliderGroup;
            int groupIndex = item.colliderGroups.IndexOf(group);
            if(groupIndex < 0 || group == null || group.colliders == null) return null;
            int colliderIndex = -1;
            if(damager.isColliderOnly) {
                colliderIndex = group.colliders.IndexOf(damager.colliderOnly);
                if(colliderIndex < 0) return null;
            }
            if(sentHeldStab != null && sentHeldStab.itemId == itemNetworkData.networkedId && sentHeldStab.holderId == holderId &&
               sentHeldStab.creatureId == id && sentHeldStab.colliderGroup == groupIndex && sentHeldStab.colliderIndex == colliderIndex) return sentHeldStab;
            return new ItemHeldStabPacket(itemNetworkData.networkedId, holderId, id, groupIndex, colliderIndex);
        }

        private static bool IsHeldPierceContact(CollisionInstance collision) {
            return collision != null && collision.damageStruct.damageType == DamageType.Pierce &&
                !collision.damageStruct.penetrationFromThrow && collision.damageStruct.penetration != DamageStruct.Penetration.None &&
                collision.damageStruct.penetrationJoint != null && collision.damageStruct.hitRagdollPart != null &&
                collision.damageStruct.damager != null;
        }

        private void UpdateHeldStab() {
            ItemHeldStabPacket stab = itemNetworkData?.heldStab;
            var sync = ModManager.clientSync;
            if(stab == null || IsSending() || item == null || item.mainHandler == null || sync == null ||
               !sync.syncData.players.TryGetValue(stab.holderId, out PlayerNetworkData holder) || holder.creature == null ||
               item.mainHandler.creature != holder.creature ||
               !sync.syncData.creatures.TryGetValue(stab.creatureId, out CreatureNetworkData target) || target.creature == null ||
               target.creature.ragdoll == null || stab.colliderGroup < 0 || stab.colliderGroup >= item.colliderGroups.Count) {
                RestoreHeldStabCollisions();
                return;
            }

            Ragdoll targetRagdoll = target.creature.ragdoll;
            if(appliedHeldStab == stab && appliedStabTarget == targetRagdoll && appliedStabTargetState == targetRagdoll.state) return;
            RestoreHeldStabCollisions();
            ColliderGroup blade = item.colliderGroups[stab.colliderGroup];
            if(blade == null || blade.colliders == null || stab.colliderIndex < -1 || stab.colliderIndex >= blade.colliders.Count) return;

            foreach(RagdollPart part in targetRagdoll.parts) {
                if(part == null || part.colliderGroup == null || part.colliderGroup.colliders == null) continue;
                foreach(Collider targetCollider in part.colliderGroup.colliders) {
                    if(stab.colliderIndex >= 0) IgnoreHeldStabCollision(blade.colliders[stab.colliderIndex], targetCollider);
                    else foreach(Collider collider in blade.colliders) IgnoreHeldStabCollision(collider, targetCollider);
                }
            }
            appliedHeldStab = stab;
            appliedStabTarget = targetRagdoll;
            appliedStabTargetState = targetRagdoll.state;
        }

        private void IgnoreHeldStabCollision(Collider blade, Collider target) {
            if(blade == null || target == null || Physics.GetIgnoreCollision(blade, target)) return;
            Physics.IgnoreCollision(blade, target, true);
            heldStabIgnores.Add((blade, target));
        }

        private void RestoreHeldStabCollisions() {
            foreach(var pair in heldStabIgnores) {
                if(pair.blade != null && pair.target != null) Physics.IgnoreCollision(pair.blade, pair.target, false);
            }
            heldStabIgnores.Clear();
            appliedHeldStab = null;
            appliedStabTarget = null;
        }
    }
}
