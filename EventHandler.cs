using AMP.Extension;
using AMP.GameInteraction;
using AMP.Data;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using AMP.Threading;
using System;
using System.Collections.Generic;
using System.Linq;
using ThunderRoad;
using UnityEngine;

namespace AMP {
    internal class EventHandler : MonoBehaviour {

        #region Global Event Registering
        private static bool registered = false;

        public static void RegisterGlobalEvents() {
            if(registered) return;
            EventManager.onLevelLoad           += EventManager_onLevelLoad;
            EventManager.onLevelUnload         += EventManager_onLevelUnload;
            Item.OnItemSpawn                   += EventManager_onItemSpawn;
            EventManager.onCreatureSpawn       += EventManager_onCreatureSpawn;
            EventManager.onCreatureAttacking   += EventManager_onCreatureAttacking;
            EventManager.OnSpellUsed           += EventManager_OnSpellUsed;
            EventManager.onPossess             += EventManager_onPossess;
            EventManager.OnPlayerPrefabSpawned += EventManager_OnPlayerSpawned;
            EventManager.OnItemBrokenEnd       += EventManager_OnItemBrokenEnd;
            EventManager.onCreatureKill        += EventManager_onCreatureKill;
            CrystalHuntSync.RegisterEvents();

            Catalog.gameData.deathSlowMoRatio = 1f;
            registered = true;
        }

        public static void UnRegisterGlobalEvents() {
            if(!registered) return;
            EventManager.onLevelLoad           -= EventManager_onLevelLoad;
            EventManager.onLevelUnload         -= EventManager_onLevelUnload;
            Item.OnItemSpawn                   -= EventManager_onItemSpawn;
            EventManager.onCreatureSpawn       -= EventManager_onCreatureSpawn;
            EventManager.onCreatureAttacking   -= EventManager_onCreatureAttacking;
            EventManager.OnSpellUsed           -= EventManager_OnSpellUsed;
            EventManager.onPossess             -= EventManager_onPossess;
            EventManager.OnPlayerPrefabSpawned -= EventManager_OnPlayerSpawned;
            EventManager.OnItemBrokenEnd       -= EventManager_OnItemBrokenEnd;
            EventManager.onCreatureKill        -= EventManager_onCreatureKill;
            CrystalHuntSync.UnregisterEvents();

            Catalog.gameData.deathSlowMoRatio = 0.05f;
            registered = false;
        }
        #endregion

        #region Global Event Handlers
        private static void EventManager_onLevelLoad(LevelData levelData, LevelData.Mode mode, EventTime eventTime) {
            if(ModManager.clientInstance == null) return;

            if(eventTime == EventTime.OnEnd) {
                foreach(PlayerNetworkData playerSync in ModManager.clientSync.syncData.players.Values) {
                    playerSync.receivedPos = false;
                }

                LevelFunc.EnableRespawning();
                LevelFunc.UpdateBookAvailability();
                LevelFunc.DisableCleanup();

                CrystalHuntSync.OnLevelLoaded();
            } else if(eventTime == EventTime.OnStart) {
                ModManager.clientInstance.allowTransmission = false;
                ModManager.clientInstance.levelItemsFromServer = false;

                // The player changing the level doesn't get a PrepareLevelChangePacket, so reset the other players here as well,
                // otherwise a spawn that was running during the level change can keep isSpawning stuck forever
                if(ModManager.clientSync != null) {
                    ModManager.clientSync.dalgarianDoors.Reset();
                    ModManager.clientSync.syncData.myPlayerData.creature = null;
                    foreach(PlayerNetworkData playerSync in ModManager.clientSync.syncData.players.Values.ToList()) {
                        playerSync.Despawn();
                    }
                }
            }

            string currentLevel, currentMode;
            Dictionary<string, string> options = new Dictionary<string, string>();

            bool levelInfoSuccess;
            if(eventTime == EventTime.OnStart) {
                levelInfoSuccess = LevelInfo.ReadLevelInfo(levelData, out currentLevel, out currentMode);
                if(!levelInfoSuccess) return;
                LevelFunc.SetRespawning(true, levelData.GetMode());
            } else {
                levelInfoSuccess = LevelInfo.ReadLevelInfo(out currentLevel, out currentMode, out options);
                if(!levelInfoSuccess) return;
                LevelFunc.SetRespawning(true, levelData.GetMode());
            }

            new LevelChangePacket(currentLevel, currentMode, options, eventTime).SendToServerReliable();
        }

        private static void EventManager_onLevelUnload(LevelData levelData, LevelData.Mode mode, EventTime eventTime) {
            ModManager.clientInstance.allowTransmission = false;
        }

        private static void EventManager_onItemSpawn(Item item) {
            if(ModManager.clientInstance == null) return;
            ClientSync sync = ModManager.clientSync;
            if(sync == null || item == null) return;
            if(!ModManager.clientInstance.allowTransmission) return;

            MeteorVisuals.WatchImpact(item, sync);
            float spawnTime = item.spawnTime;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync) return;
                sync.skipRespawning = true;
                sync.synchronizationThreadWait = 0f;

                // The spell fires the projectile in the spawn callback, after this event.
                if(item != null && item.spawnTime == spawnTime) sync.SyncItemIfNotAlready(item, projectileOnly: true);
            });
        }

        private static void EventManager_onCreatureKill(Creature creature, Player player, CollisionInstance collisionInstance, EventTime eventTime) {
            // TODO: Remove once the game fixes it (or maybe its caused by the mp mod... dunno...)
            if(eventTime == EventTime.OnStart) {
                if(creature != null && creature.brain != null && creature.brain.instance != null) {
                    BrainModuleDetection bmd = creature.brain.instance.GetModule<BrainModuleDetection>(false);
                    if(bmd != null && bmd.defenseCollider == null) {
                        bmd.Load(creature);
                    }
                }
            }
        }

        private static void EventManager_onCreatureSpawn(Creature creature) {
            if(ModManager.clientInstance == null) return;
            if(ModManager.clientSync     == null) return;
            if(!ModManager.clientInstance.allowTransmission) return;

            //ModManager.clientSync.SyncCreatureIfNotAlready(creature);
            Dispatcher.Enqueue(() => {
                ModManager.clientSync.synchronizationThreadWait = 0f;
            });
        }

        private static void EventManager_onCreatureAttacking(Creature attacker, Creature targetCreature, Transform targetTransform, BrainModuleAttack.AttackType type, BrainModuleAttack.AttackStage stage) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.allowTransmission != true || attacker == null ||
               type != BrainModuleAttack.AttackType.Melee || stage != BrainModuleAttack.AttackStage.WindUp) return;
            var network = attacker.GetComponent<NetworkCreature>();
            var npc = network?.creatureNetworkData;
            if(npc == null || npc.networkedId <= 0 || !network.IsSending()) return;
            if(!attacker.ReadCurrentAttack(out string attackId, out float speedMultiplier)) return;

            sync.SyncCreatureTarget(npc);
            var attackTarget = CreatureTargetPacket.Identify(sync.syncData, targetTransform != null
                ? targetTransform.GetComponentInParent<Creature>() : targetCreature);
            attacker.ReadStance(out string stanceId, out _);
            new CreatureAnimationPacket(npc.networkedId, stanceId, attackId, speedMultiplier,
                attacker.transform.eulerAngles.y, attackTarget).SendToServerReliable();
            Log.Debug(Defines.CLIENT, $"NPC {npc.networkedId} melee {attackId} toward {CreatureTargetPacket.Describe(attackTarget.id, attackTarget.generation)}.");
        }

        private static void EventManager_OnSpellUsed(string spellId, Creature creature, Side side) {
            NetworkCreature networkCreature = creature.GetComponent<NetworkCreature>();
            if(networkCreature != null) {
                NpcGravityThrowSync.Watch(networkCreature, side);
                if(spellId == "Gravity" && networkCreature is NetworkLocalPlayer local) local.TrackFocusGravity(side);
                networkCreature.OnSpellUsed(spellId, side);
            }
        }
        #endregion


        private static void EventManager_OnItemBrokenEnd(Breakable breakable, PhysicBody[] pieces) {
            if(breakable.LinkedItem != null) {
                NetworkItem networkItem = breakable.LinkedItem.GetComponent<NetworkItem>();
                if(networkItem != null) {
                    networkItem.OnBreak(breakable, pieces);
                }
            }
        }

        private static void EventManager_onPossess(Creature creature, EventTime eventTime) {
            if(ModManager.clientSync == null) return;
            foreach(NetworkLocalPlayer nlp in FindObjectsOfType<NetworkLocalPlayer>()) {
                Destroy(nlp);
            }
            ModManager.clientSync.syncData.myPlayerData.creature = null;

            //if(ModManager.clientSync != null && creature != null) {
            //    NetworkLocalPlayer nlp = creature.gameObject.GetElseAddComponent<NetworkLocalPlayer>();
            //    nlp.creature = creature;
            //    ModManager.clientSync.syncData.myPlayerData.creature = creature;
            //    NetworkLocalPlayer.Instance.SendHealthPacket();
            //}
        }

        private static void EventManager_OnPlayerSpawned() {
            if(AreaManager.Instance == null) return;
            if(AreaManager.Instance.CurrentTree == null) return;
            if(AreaManager.Instance.CurrentTree.Count == 0) return;
            if(AreaManager.Instance.CurrentArea == AreaManager.Instance.CurrentTree[0]) return;

            AreaManager.Instance.CurrentTree[0].OnPlayerEnter(AreaManager.Instance.CurrentArea);
        }
    }
}
