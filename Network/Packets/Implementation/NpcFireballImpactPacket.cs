using AMP.Data;
using AMP.Events;
using AMP.GameInteraction;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System.Linq;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_FIREBALL_IMPACT)]
    public class NpcFireballImpactPacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public int spawnId;
        [SyncedVar] public Vector3 position;
        [SyncedVar] public Vector3 normal;
        [SyncedVar] public string sourceMaterial;
        [SyncedVar] public string targetMaterial;
        [SyncedVar] public float intensity;
        [SyncedVar] public bool activeDamage;
        [SyncedVar] public int targetId;
        [SyncedVar] public int targetGeneration;
        [SyncedVar] public float damage;

        public NpcFireballImpactPacket() { }

        internal NpcFireballImpactPacket(ItemNetworkData item, CollisionInstance collision, int targetId,
                                         int targetGeneration, float damage) {
            itemId = item.networkedId;
            spawnId = item.npcFireballSpawnId;
            position = collision.contactPoint;
            normal = collision.contactNormal;
            sourceMaterial = collision.sourceMaterial?.id ?? "";
            targetMaterial = collision.targetMaterial?.id ?? "";
            intensity = collision.intensity;
            activeDamage = collision.damageStruct.active;
            this.targetId = targetId;
            this.targetGeneration = targetGeneration;
            this.damage = damage;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!client.greeted || spawnId <= 0 || !IsFinite(position) || !IsFinite(normal) ||
               normal == Vector3.zero || !IsFinite(intensity)) return true;

            bool IsOwner(ItemNetworkData item) {
                return item.npcFireballCasterId > 0 && item.npcFireballSpawnId == spawnId &&
                       session.item_owner.TryGetValue(item.networkedId, out int owner) && owner == client.ClientId;
            }

            // Short flights can finish before the caster receives its item ID.
            ItemNetworkData fireball = itemId > 0
                ? (session.items.TryGetValue(itemId, out ItemNetworkData found) ? found : null)
                : session.items.Values.FirstOrDefault(IsOwner);
            if(fireball == null || !IsOwner(fireball)) return true;

            lock(fireball) {
                if(fireball.npcFireballImpacted || !session.items.ContainsKey(fireball.networkedId)) return true;
                fireball.npcFireballImpacted = true;
                itemId = fireball.networkedId;
                intensity = Mathf.Clamp01(intensity);

                ClientData target = targetId > 0 && targetId != client.ClientId && damage > 0 && IsFinite(damage)
                    ? session.GetClientById(targetId)
                    : null;
                if(target != null) {
                    lock(target.player) {
                        if(!target.player.HasAvatar(targetGeneration)) damage = 0;
                        if(damage > 0) {
                            target.player.lastDamager = null;
                            ServerEvents.InvokeOnPlayerDamaged(target, -damage, null);
                        }
                    }
                } else {
                    damage = 0;
                }

                Log.Debug(Defines.SERVER, $"NPC fireball {itemId} (caster {fireball.npcFireballCasterId}, launch {spawnId}) hit at {position}. Target {targetId}, relayed damage {damage:0.##}.");
                server.SendToAllExcept(this, client.ClientId);
                new ItemDespawnPacket(itemId).ProcessServer(server, client);
            }
            return true;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;

            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.items.TryGetValue(itemId, out var fireball) ||
                   fireball.npcFireballCasterId <= 0 || fireball.npcFireballImpacted) return;

                fireball.npcFireballImpacted = true;
                if(fireball.clientsideItem != null) fireball.clientsideItem.GetComponent<NpcFireball>()?.StopFlight();
                if(LevelInfo.IsLoading()) return;

                Log.Debug(Defines.CLIENT, $"NPC fireball {itemId} (caster {fireball.npcFireballCasterId}) hit at {position}.");
                if(targetId == client.ClientId && damage > 0) {
                    var player = sync.syncData.myPlayerData;
                    Creature creature = player.creature;
                    if(player.HasAvatar(targetGeneration) && creature != null && creature == Player.currentCreature &&
                       creature.initialized && !creature.isKilled) {
                        float previous = creature.currentHealth;
                        creature.Damage(damage, DamageType.Energy);
                        Log.Debug(Defines.CLIENT, $"NPC fireball {itemId} HP {previous:0.##} -> {creature.currentHealth:0.##}.");
                    }
                }
                if(LevelInfo.IsInActiveArea(position)) PlayImpact();
            });
            return true;
        }

        private void PlayImpact() {
            if(string.IsNullOrEmpty(sourceMaterial) || string.IsNullOrEmpty(targetMaterial)) return;
            MaterialData source = Catalog.GetData<MaterialData>(sourceMaterial, false);
            MaterialData target = Catalog.GetData<MaterialData>(targetMaterial, false);
            if(source == null || target == null) return;
            var effect = source.GetCollision(target) ?? target.GetCollision(source);
            if(effect?.effects == null) return;

            var collision = new CollisionInstance(new DamageStruct(DamageType.Energy, damage), source, target);
            collision.damageStruct.active = activeDamage;
            collision.contactPoint = position;
            collision.contactNormal = normal;
            collision.intensity = intensity;
            EffectInstance.Spawn(effect.effects, position, Quaternion.LookRotation(normal), intensity,
                                 collisionInstance: collision, fromPlayer: false)?.Play(skipLoops: true);
        }

        private static bool IsFinite(float value) {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value) {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }
    }
}
