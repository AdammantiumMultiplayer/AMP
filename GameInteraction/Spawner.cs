using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.SupportFunctions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal class Spawner {

        #region Player
        internal static void TrySpawnPlayer(PlayerNetworkData pnd) {
            if(!ModManager.clientInstance.allowTransmission) return;
            if(LevelInfo.IsLoading()) return;
            if(pnd.creature != null || pnd.isSpawning || !pnd.HasAppearance) return;

            CreatureData creatureData = Catalog.GetData<CreatureData>(pnd.creatureId);
            if(creatureData == null) { // If the client doesnt have the creature, just spawn a HumanMale or HumanFemale (happens when mod is not installed)
                string creatureId = new System.Random().Next(0, 2) == 1 ? "HumanMale" : "HumanFemale";

                Log.Err(Defines.CLIENT, $"Couldn't find playermodel for {pnd.name} ({pnd.creatureId}), please check you mods. Instead {creatureId} is used now.");
                creatureData = Catalog.GetData<CreatureData>(creatureId);
            }
            if(creatureData != null) {
                int spawnRequest = ++pnd.spawnRequest;
                pnd.isSpawning = true;
                pnd.spawnStartTime = Time.unscaledTime;
                Vector3 position = pnd.position;
                float rotationY = pnd.rotationY;

                creatureData.containerID = "Empty";

                ModManager.clientSync.StartCoroutine(creatureData.SpawnCoroutine(position, rotationY, ModManager.instance.transform, pooled: false, callback: (creature) => {
                    if(spawnRequest != pnd.spawnRequest) {
                        // The level changed or the spawn timed out in the meantime, so this creature is outdated
                        Log.Debug(Defines.CLIENT, $"Discarding outdated spawn for Player {pnd.name} ({pnd.clientId})");
                        try {
                            creature.Despawn();
                        } catch(Exception) {
                            UnityEngine.Object.Destroy(creature.gameObject);
                        }
                        return;
                    }

                    try {
                        SetupPlayerCreature(pnd, creature);
                        Log.Debug(Defines.CLIENT, $"Spawned Character for Player {pnd.name} ({pnd.clientId} / {pnd.creatureId})");
                    } catch(Exception e) {
                        Log.Err(Defines.CLIENT, $"Setting up the character for Player {pnd.name} ({pnd.clientId}) failed: {e}");
                        if(spawnRequest == pnd.spawnRequest) pnd.Despawn();
                    } finally {
                        if(spawnRequest == pnd.spawnRequest) pnd.isSpawning = false;
                    }
                }));

            }
        }

        private static void SetupPlayerCreature(PlayerNetworkData pnd, Creature creature) {
            pnd.creature = creature;

            creature.SetFaction(2); // Should be the Player Layer so wont get ignored by the ai anymore

            NetworkPlayerCreature networkPlayerCreature = pnd.StartNetworking();

            if(!Config.PLAYER_FULL_BODY_SYNCING) {
                IKControllerFIK ik = creature.GetComponentInChildren<IKControllerFIK>();

                try {
                    Transform handLeftTarget = new GameObject("HandLeftTarget" + pnd.clientId).transform;
                    handLeftTarget.parent = creature.transform;
                    #if DEBUG_INFO
                    TextMesh tm = handLeftTarget.gameObject.AddComponent<TextMesh>();
                    tm.text = "L";
                    tm.alignment = TextAlignment.Center;
                    tm.anchor = TextAnchor.MiddleCenter;
                    #endif
                    networkPlayerCreature.handLeftTarget = handLeftTarget;
                    ik.SetHandAnchor(Side.Left, handLeftTarget);
                } catch(Exception) { Log.Err($"[Err] {pnd.clientId} ik target for left hand failed."); }

                try {
                    Transform handRightTarget = new GameObject("HandRightTarget" + pnd.clientId).transform;
                    handRightTarget.parent = creature.transform;
                    #if DEBUG_INFO
                    TextMesh tm = handRightTarget.gameObject.AddComponent<TextMesh>();
                    tm.text = "R";
                    tm.alignment = TextAlignment.Center;
                    tm.anchor = TextAnchor.MiddleCenter;
                    #endif
                    networkPlayerCreature.handRightTarget = handRightTarget;
                    ik.SetHandAnchor(Side.Right, handRightTarget);
                } catch(Exception) { Log.Err($"[Err] {pnd.clientId} ik target for right hand failed."); }

                try {
                    Transform headTarget = new GameObject("HeadTarget" + pnd.clientId).transform;
                    headTarget.parent = creature.transform;
                    #if DEBUG_INFO
                    TextMesh tm = headTarget.gameObject.AddComponent<TextMesh>();
                    tm.text = "H";
                    tm.alignment = TextAlignment.Center;
                    tm.anchor = TextAnchor.MiddleCenter;
                    #endif
                    networkPlayerCreature.headTarget = headTarget;
                    ik.SetLookAtTarget(headTarget);
                } catch(Exception) { Log.Err($"[Err] {pnd.clientId} ik target for head failed."); }

                if(ik != null) {
                    ik.handLeftEnabled = true;
                    ik.handRightEnabled = true;
                }
            }

            HealthbarObject healthbarObject = new GameObject().AddComponent<HealthbarObject>();
            healthbarObject.transform.parent = creature.transform;
            healthbarObject.transform.localPosition = new Vector3(0, 2.4f, 0);
            
            healthbarObject.SetText(pnd.name);
            networkPlayerCreature.healthBar = healthbarObject;

            creature.gameObject.name = pnd.name;

            var modules = creature.brain?.instance?.modules;
            if(modules != null) {
                foreach(BrainData.Module module in modules) {
                    module.Unload();
                }
                modules.Clear();
            }

            creature.maxHealth = 1000;
            creature.currentHealth = creature.maxHealth;

            creature.isPlayer = false;

            foreach(RagdollPart ragdollPart in creature.ragdoll.parts) {
                //foreach(HandleRagdoll hr in ragdollPart.handles) { UnityEngine.Object.Destroy(hr.gameObject); }// hr.enabled = false;
                //ragdollPart.handles.Clear();
                ragdollPart.DisableCharJointLimit();
            }
            creature.PreventDismemberment();

            CreatureEquipment.Apply(pnd);

            creature.SetHeight(pnd.height);
            creature.SetSelfCollision(false);

            // Need to do that, otherwise players are seen as still alive, so waves dont spawn new enemies
            // Creature.all.Remove(creature);
            // Creature.allActive.Remove(creature);
            creature.countTowardsMaxAlive = false;

            creature.lastInteractionTime = Time.time;
        }
        #endregion

        #region NPCs
        internal static void TrySpawnCreature(CreatureNetworkData creatureSync) {
            if(ModManager.clientInstance?.allowTransmission != true || LevelInfo.IsLoading()) return;
            if(creatureSync.creature != null || creatureSync.awaitingDespawn) return;

            var sync = ModManager.clientSync;
            int networkId = creatureSync.networkedId;
            if(sync == null || !sync.syncData.creatures.TryGetValue(networkId, out var tracked) || tracked != creatureSync) return;

            float now = Time.unscaledTime;
            if(!creatureSync.spawn.IsDue(now)) return;
            if(creatureSync.isSpawning) {
                FailSpawn(ref creatureSync.spawn, $"Timed out spawning NPC {creatureSync.creatureType} ({networkId}).");
                return;
            }
            if(!LevelInfo.IsInActiveArea(creatureSync.position)) return;

            int attempt = creatureSync.spawn.Begin(now);
            try {
                CreatureData creatureData = Catalog.GetData<CreatureData>(creatureSync.creatureType, false);
                if(creatureData == null) {
                    string fallbackId = new System.Random().Next(0, 2) == 1 ? "HumanMale" : "HumanFemale";
                    creatureData = Catalog.GetData<CreatureData>(fallbackId, false);
                    if(creatureData != null && !creatureSync.spawn.HasFailed)
                        Log.Warn(Defines.CLIENT, $"Couldn't find NPC {creatureSync.creatureType}. Using {fallbackId}.");
                }
                if(creatureData == null) {
                    FailSpawn(ref creatureSync.spawn, $"Couldn't spawn {creatureSync.creatureType}. #SNHE003");
                    return;
                }

                creatureData.containerID = "Empty";
                sync.StartCoroutine(SpawnCreatureReplica(sync, creatureSync, creatureData, attempt));
            } catch(Exception e) {
                if(creatureSync.spawn.IsCurrent(attempt))
                    FailSpawn(ref creatureSync.spawn, $"Couldn't start spawning NPC {creatureSync.creatureType} ({networkId}): {e}");
            }
        }

        private static IEnumerator SpawnCreatureReplica(ClientSync sync, CreatureNetworkData data, CreatureData prefab, int attempt) {
            int networkId = data.networkedId;
            yield return prefab.SpawnCoroutine(data.position, data.rotationY, ModManager.instance.transform, callback: creature => {
                bool current = data.spawn.IsCurrent(attempt);
                if(!current || !CanFinishSpawn(sync) ||
                   !sync.syncData.creatures.TryGetValue(networkId, out var tracked) || tracked != data || data.awaitingDespawn) {
                    if(current) data.spawn.Complete();
                    if(creature != data.creature) DiscardSpawn(creature);
                    return;
                }
                if(creature == null) {
                    FailSpawn(ref data.spawn, $"Spawn returned no NPC for {data.creatureType} ({networkId}).");
                    return;
                }

                try {
                    creature.LoadCoroutine(prefab);
                    data.creature = creature;
                    creature.SetFaction(data.factionId);
                    creature.maxHealth = data.maxHealth;
                    creature.currentHealth = data.maxHealth;
                    CreatureEquipment.Apply(creature, data.colors, data.equipment, data.ethnicGroup);
                    creature.SetHeight(data.height);
                    creature.transform.position = data.position;
                    creature.countTowardsMaxAlive = false;
                    creature.lastInteractionTime = Time.time;

                    var networkCreature = data.StartNetworking();
                    if(networkCreature != null && !networkCreature.IsSending())
                        creature.ApplyStance(data.stanceId, data.idlePoseId);
                    data.spawn.Complete();
                } catch(Exception e) {
                    FailSpawn(ref data.spawn, $"Couldn't set up NPC {data.creatureType} ({networkId}): {e}");
                    DiscardSpawn(creature, () => data.networkCreature?.UnregisterEvents());
                    data.DetachReplica();
                }
            });
            // The game can finish the coroutine without a callback if the prefab fails or is filtered.
            if(data.spawn.IsCurrent(attempt))
                FailSpawn(ref data.spawn, $"Spawn finished without an NPC for {data.creatureType} ({networkId}).");
        }
        #endregion

        #region Items
        internal static void TrySpawnItem(ItemNetworkData data) {
            if(ModManager.clientInstance?.allowTransmission != true || LevelInfo.IsLoading()) return;
            if(data.clientsideItem != null) return;

            var sync = ModManager.clientSync;
            int networkId = data.networkedId;
            if(sync == null || !sync.syncData.items.TryGetValue(networkId, out var tracked) || tracked != data) return;

            float now = Time.unscaledTime;
            if(!data.spawn.IsDue(now)) return;
            if(data.isSpawning) {
                FailSpawn(ref data.spawn, $"Timed out spawning item {data.dataId} ({networkId}).");
                return;
            }
            if(!LevelInfo.IsInActiveArea(data.position)) return;

            int attempt = data.spawn.Begin(now);
            try {
                bool isMeteor = data.isMagicProjectile && data.dataId == MeteorVisuals.ItemId;
                ItemData prefab;
                if(isMeteor) {
                    prefab = MeteorVisuals.GetItemData();
                } else if(data.isMagicProjectile) {
                    prefab = (Catalog.GetData<SpellData>(data.dataId, false) as SpellCastProjectile)?.projectileData;
                } else {
                    prefab = Catalog.GetData<ItemData>(data.dataId, false);
                }
                if(prefab == null && !isMeteor) {
                    string fallbackId = DataReplacementFinder.FindItemReplacement(data.category, data.dataId);
                    prefab = Catalog.GetData<ItemData>(fallbackId, false);
                    if(prefab?.prefabLocation != null && !data.spawn.HasFailed)
                        Log.Warn(Defines.CLIENT, $"Couldn't find item {data.dataId}. Using {fallbackId}.");
                }
                if(prefab?.prefabLocation == null) {
                    FailSpawn(ref data.spawn, $"Couldn't spawn {data.dataId}. #SNHE002 ({networkId})");
                    return;
                }

                prefab.SpawnAsync(item => {
                    bool current = data.spawn.IsCurrent(attempt);
                    if(!current || !CanFinishSpawn(sync) ||
                       !sync.syncData.items.TryGetValue(networkId, out var active) || active != data) {
                        if(current) data.spawn.Complete();
                        if(item != data.clientsideItem) DiscardSpawn(item);
                        return;
                    }
                    if(item == null) {
                        FailSpawn(ref data.spawn, $"Spawn returned no item for {data.dataId} ({networkId}).");
                        return;
                    }

                    try {
                        data.clientsideItem = item;
                        data.StartNetworking();
                        SetupProjectile(data, item, isMeteor);
                        data.spawn.Complete();
                        Log.Debug(Defines.CLIENT, $"Item {data.dataId} ({networkId}) spawned from server.");
                    } catch(Exception e) {
                        FailSpawn(ref data.spawn, $"Couldn't set up item {data.dataId} ({networkId}): {e}");
                        DiscardSpawn(item, () => data.networkItem?.UnregisterEvents());
                        data.DetachReplica();
                    }
                }, data.position, Quaternion.Euler(data.rotation), null, false);
            } catch(Exception e) {
                if(data.spawn.IsCurrent(attempt))
                    FailSpawn(ref data.spawn, $"Couldn't start spawning item {data.dataId} ({networkId}): {e}");
            }
        }

        private static void SetupProjectile(ItemNetworkData data, Item item, bool isMeteor) {
            if(isMeteor) {
                // The caster owns the collision. The replica only follows the synced pose.
                item.physicBody.isKinematic = true;
                item.SetColliders(false, force: true);
                item.mainCollisionHandler.active = false;
                ItemMagicAreaProjectile meteor = item.GetComponentInChildren<ItemMagicAreaProjectile>(true);
                if(meteor != null && !data.meteorImpacted) item.gameObject.AddComponent<MeteorVisuals>().PlayFlight(meteor);
                return;
            }
            if(!data.isMagicProjectile) return;

            ItemMagicProjectile projectile = item.GetComponentInChildren<ItemMagicProjectile>();
            if(projectile == null) projectile = item.GetComponentInChildren<ItemMagicAreaProjectile>();
            if(projectile == null || !(Catalog.GetData<SpellData>(data.dataId, false) is SpellCastProjectile spell)) return;

            projectile.guidance = GuidanceMode.NonGuided;
            projectile.homing = false;
            projectile.speed = 50f;
            projectile.allowDeflect = false;
            projectile.imbueEnergyTransfered = spell.projectileImbueEnergyTransferred;
            projectile.imbueSpellCastCharge = spell;
            projectile.Fire(Vector3.one, GetProjectileEffect(spell, data.useFireStaffEffect));
        }

        private static bool CanFinishSpawn(ClientSync sync) {
            return ModManager.clientSync == sync && ModManager.clientInstance?.allowTransmission == true && !LevelInfo.IsLoading();
        }

        private static void FailSpawn(ref ReplicaSpawn spawn, string reason) {
            if(spawn.Fail(Time.unscaledTime)) Log.Err(Defines.CLIENT, reason);
        }

        private static void DiscardSpawn(ThunderEntity entity, Action unregister = null) {
            if(entity == null) return;
            try {
                unregister?.Invoke();
                entity.Despawn();
            } catch(Exception e) {
                Log.Err(Defines.CLIENT, $"Couldn't discard a failed replica: {e}");
                UnityEngine.Object.Destroy(entity.gameObject);
            }
        }

        private static EffectData GetProjectileEffect(SpellCastProjectile spell, bool useFireStaffEffect) {
            if(useFireStaffEffect && spell.imbueHitProjectileEffectData != null) return spell.imbueHitProjectileEffectData;
            return spell.GetFieldValue<EffectData>("meteorEffectData") ?? spell.imbueUseProjectileEffectData;
        }
        #endregion
    
    }
}
