using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using System;
using System.Runtime.CompilerServices;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal class NpcFireball : MonoBehaviour {
        internal const string SpellId = "Fire";

        private static readonly ConditionalWeakTable<SpellCastProjectile, object> watchedSpells =
            new ConditionalWeakTable<SpellCastProjectile, object>();
        private static readonly ConditionalWeakTable<Item, Cast> localCasts =
            new ConditionalWeakTable<Item, Cast>();

        private EffectInstance flight;

        internal static void Watch(Creature caster, Side side, CreatureNetworkData creatureData) {
            if(caster == null || caster.isPlayer || creatureData == null || creatureData.networkedId <= 0 ||
               !(caster.mana?.GetCaster(side)?.spellInstance is SpellCastProjectile spell) ||
               spell.id != SpellId || watchedSpells.TryGetValue(spell, out _)) return;

            watchedSpells.Add(spell, new object());
            spell.OnFireballThrowEvent += OnThrow;
        }

        private static void OnThrow(SpellCastProjectile spell, ItemMagicProjectile projectile) {
            ClientSync sync = ModManager.clientSync;
            Item item = projectile?.item;
            Creature caster = item?.lastHandler?.creature;
            if(sync == null || item == null || caster == null || caster.isPlayer ||
               caster.GetComponent<NetworkPlayerCreature>() != null ||
               !caster.TryGetComponent(out NetworkCreature networkCreature) ||
               !networkCreature.IsSending()) return;

            var creatureData = networkCreature.creatureNetworkData;
            if(creatureData == null || creatureData.networkedId <= 0) return;

            var cast = new Cast(sync, caster, creatureData.networkedId, item.spawnTime);
            localCasts.Remove(item);
            localCasts.Add(item, cast);
            sync.SyncItemIfNotAlready(item, projectileOnly: true);
            if(cast.itemData != null) projectile.OnProjectileCollisionEvent += OnImpact;
        }

        internal static void Register(ItemNetworkData itemData) {
            if(!TryGetCast(itemData.clientsideItem, out Cast cast)) return;
            cast.itemData = itemData;
            itemData.npcFireballCasterId = cast.casterId;
            itemData.npcFireballSpawnId = itemData.clientsideId;
        }

        private static bool TryGetCast(Item item, out Cast cast) {
            cast = null;
            return item != null && localCasts.TryGetValue(item, out cast) &&
                   cast.sync.TryGetTarget(out var sync) && sync == ModManager.clientSync &&
                   cast.spawnTime == item.spawnTime;
        }

        internal static bool RecordPlayerHit(CollisionInstance collision, int playerId, int generation) {
            Item source = collision.sourceColliderGroup?.collisionHandler?.item;
            if(!TryGetCast(source, out Cast cast) || cast.itemData == null ||
               source.lastHandler?.creature != cast.caster) return false;

            Damager damager = collision.damageStruct.damager;
            if(damager?.data == null || !collision.damageStruct.active) return false;

            float multiplier = damager.data.GetTier(damager.collisionHandler).playerDamageMultiplier;
            cast.playerDamage = Mathf.Clamp(collision.damageStruct.damage * multiplier,
                                             damager.data.playerMinDamage, damager.data.playerMaxDamage);
            cast.hit = collision;
            cast.hitPart = collision.damageStruct.hitRagdollPart;
            cast.targetId = playerId;
            cast.targetGeneration = generation;
            return true;
        }

        private static void OnImpact(ItemMagicProjectile projectile, CollisionInstance collision) {
            projectile.OnProjectileCollisionEvent -= OnImpact;
            if(!TryGetCast(projectile.item, out Cast cast) || cast.itemData == null ||
               ModManager.clientInstance?.allowTransmission != true) return;

            localCasts.Remove(projectile.item);
            RagdollPart hitPart = collision.damageStruct.hitRagdollPart;
            bool hitRemotePlayer = ReferenceEquals(cast.hit, collision) && cast.hitPart == hitPart;
            Creature victim = hitPart?.ragdoll?.creature;
            int nativeTarget = 0;
            if(victim != null && victim == Player.currentCreature) {
                nativeTarget = ModManager.clientInstance.netclient.ClientId;
                Log.Debug(Defines.CLIENT, $"NPC fireball from caster {cast.casterId} (launch {cast.itemData.npcFireballSpawnId}) hit at {collision.contactPoint}. Local HP {victim.currentHealth:0.##}.");
            }
            new NpcFireballImpactPacket(cast.itemData, collision,
                hitRemotePlayer ? cast.targetId : nativeTarget,
                hitRemotePlayer ? cast.targetGeneration : 0,
                hitRemotePlayer ? cast.playerDamage : 0f).SendToServerReliable();
        }

        internal void PlayFlight(Item item) {
            item.physicBody.isKinematic = true;
            item.SetColliders(false, force: true);
            item.mainCollisionHandler.active = false;
            foreach(Handle handle in item.handles) handle.SetTouch(false);

            ItemMagicProjectile projectile = item.GetComponentInChildren<ItemMagicProjectile>(true);
            if(projectile == null || !(Catalog.GetData<SpellData>(SpellId) is SpellCastProjectile spell)) return;
            flight = spell.projectileEffectData?.Spawn(projectile.transform);
            flight?.Play();
        }

        internal void StopFlight() {
            flight?.Despawn();
            flight = null;
        }

        private void OnDisable() {
            StopFlight();
        }

        private sealed class Cast {
            internal readonly WeakReference<ClientSync> sync;
            internal readonly Creature caster;
            internal readonly int casterId;
            internal readonly float spawnTime;
            internal ItemNetworkData itemData;
            internal CollisionInstance hit;
            internal RagdollPart hitPart;
            internal int targetId;
            internal int targetGeneration;
            internal float playerDamage;

            internal Cast(ClientSync sync, Creature caster, int casterId, float spawnTime) {
                this.sync = new WeakReference<ClientSync>(sync);
                this.caster = caster;
                this.casterId = casterId;
                this.spawnTime = spawnTime;
            }
        }
    }
}
