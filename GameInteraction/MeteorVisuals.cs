using AMP.Extension;
using AMP.Network.Client;
using AMP.Network.Packets.Implementation;
using ThunderRoad;
using ThunderRoad.Skill.SpellMerge;
using UnityEngine;

namespace AMP.GameInteraction {
    internal class MeteorVisuals : MonoBehaviour {
        internal const string ItemId = "Meteor";
        private const string MergeId = "FireMerge";

        private EffectInstance flight;
        private AnimationCurve intensity;
        private float startTime;

        internal static ItemData GetItemData() {
            return Catalog.GetData<ItemData>(ItemId, false);
        }

        internal static void WatchImpact(Item item, ClientSync sync) {
            if(item == null || item.data?.id != ItemId) return;
            ItemMagicAreaProjectile projectile = item.GetComponentInChildren<ItemMagicAreaProjectile>(true);
            if(projectile == null) return;

            float spawnTime = item.spawnTime;
            projectile.OnHit += OnHit;

            void OnHit(CollisionInstance collision) {
                projectile.OnHit -= OnHit;
                if(ModManager.clientSync != sync || item.spawnTime != spawnTime ||
                   ModManager.clientInstance?.allowTransmission != true || Player.currentCreature == null ||
                   item.lastHandler?.creature != Player.currentCreature) return;

                int itemId = 0;
                foreach(var entry in sync.syncData.items) {
                    if(entry.Key > 0 && entry.Value.clientsideItem == item) {
                        itemId = entry.Key;
                        break;
                    }
                }
                new MeteorImpactPacket(itemId, collision.contactPoint, collision.contactNormal).SendToServerReliable();
            }
        }

        internal void PlayFlight(ItemMagicAreaProjectile projectile) {
            SpellMergeFire merge = Catalog.GetData<SpellMergeFire>(MergeId, false);
            if(merge == null) return;
            EffectData effect = Catalog.GetData<EffectData>(merge.meteorEffectId, false);
            flight = effect?.Spawn(projectile.transform);
            if(flight == null) return;

            intensity = merge.meteorIntensityCurve;
            startTime = Time.time;
            flight.onEffectFinished += OnFlightFinished;
            flight.Play();
        }

        internal static void PlayImpact(Vector3 position, Vector3 normal) {
            SpellMergeFire merge = Catalog.GetData<SpellMergeFire>(MergeId, false);
            if(merge == null) return;
            EffectData effect = Catalog.GetData<EffectData>(merge.meteorExplosionEffectId, false);
            effect?.Spawn(position, Quaternion.LookRotation(Vector3.forward, normal), pooled: false)?.Play();
        }

        internal void EndFlight() {
            intensity = null;
            flight?.End();
        }

        private void Update() {
            if(intensity != null) flight?.SetIntensity(intensity.Evaluate(Time.time - startTime));
        }

        private void OnFlightFinished(EffectInstance instance) {
            intensity = null;
            flight = null;
        }

        private void OnDisable() {
            if(flight == null) return;
            flight.onEffectFinished -= OnFlightFinished;
            flight.Despawn();
            flight = null;
        }
    }
}
