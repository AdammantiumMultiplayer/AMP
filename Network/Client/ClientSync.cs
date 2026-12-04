using AMP.Data;
using AMP.Datatypes;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.GameInteraction.Components;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using AMP.Resources;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Unity.Voice;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using ThunderRoad;
using UnityEngine;
using UnityEngine.UI;
using Item = ThunderRoad.Item;

namespace AMP.Network.Client {
    internal class ClientSync : MonoBehaviour {
        internal SyncData syncData = new SyncData();
        private readonly ConditionalWeakTable<Item, ItemNetworkData> localProjectiles = new ConditionalWeakTable<Item, ItemNetworkData>();

        private CancellationTokenSource threadCancel = new CancellationTokenSource();

        private float baseTickThreadTime = 0;
        private float playerTickThreadTime = 0;
        private float synchronizationThreadTime = 0;

        private Coroutine baseTickCoroutine;
        private Coroutine playerTickCoroutine;
        private Coroutine synchronizationCoroutine;

        private const int hangTime = 5;
        private const int restartTime = 20;

        // These hold no state, so one instance can be yielded over and over instead of allocating a new one per synced object
        private static readonly WaitForFixedUpdate waitForFixedUpdate = new WaitForFixedUpdate();
        private static readonly WaitForEndOfFrame waitForEndOfFrame = new WaitForEndOfFrame();
        private static readonly WaitForSeconds waitForCreaturePosition = new WaitForSeconds(0.1f);

        private NetworkLocalPlayer localPlayer;

        public void StartThreads () {
            baseTickCoroutine        = StartCoroutine(BaseTickThread());
            playerTickCoroutine      = StartCoroutine(PlayerTickThread());
            synchronizationCoroutine = StartCoroutine(SynchronizationThread());

            ModManager.clientSync.UpdateVoiceChatState();
        }

        internal int packetsSentPerSec = 0;
        internal int packetsReceivedPerSec = 0;

        private bool stopped = false;

        float time = 0f;
        void Update() {
            if(ModManager.clientInstance.netclient.ClientId <= 0) return;


            // Unscaled, so slow motion doesn't stretch the timer
            time += Time.unscaledDeltaTime;
            if(time > 1f) {
                time = 0f;

                checkCoroutines();

                // Packet Stats
#if DEBUG_NETWORK
                packetsSentPerSec = (ModManager.clientInstance.tcp != null ? ModManager.clientInstance.tcp.GetPacketsSent() : 0)
                                  + (ModManager.clientInstance.udp != null ? ModManager.clientInstance.udp.GetPacketsSent() : 0);
                packetsReceivedPerSec = (ModManager.clientInstance.tcp != null ? ModManager.clientInstance.tcp.GetPacketsReceived() : 0)
                                      + (ModManager.clientInstance.udp != null ? ModManager.clientInstance.udp.GetPacketsReceived() : 0);
#endif
            }
        }

        /// <summary>
        /// This function checks if all coroutines are current and up to date, if they haven't updated for "hangTime" it will log it.
        /// If they still haven't updated for "restartTime", they will be restarted.
        /// </summary>
        private void checkCoroutines() {
            CheckCoroutine("Base Tick",   ref baseTickThreadTime,        ref baseTickCoroutine,        BaseTickThread);
            CheckCoroutine("Player Tick", ref playerTickThreadTime,      ref playerTickCoroutine,      PlayerTickThread);
            CheckCoroutine("Sync",        ref synchronizationThreadTime, ref synchronizationCoroutine, SynchronizationThread);
        }

        private void CheckCoroutine(string name, ref float lastHeartbeat, ref Coroutine coroutine, Func<IEnumerator> start) {
            if(lastHeartbeat <= 0) return;

            float now = Time.unscaledTime;
            if(now > lastHeartbeat + restartTime) {
                Log.Err(Defines.AMP, $"{name} Coroutine restarting. It probably crashed.");
                lastHeartbeat = now;
                // Stop the old instance in case it's only hanging, otherwise both would keep running
                if(coroutine != null) StopCoroutine(coroutine);
                coroutine = StartCoroutine(start());
            } else if(now > lastHeartbeat + hangTime) {
                Log.Warn(Defines.AMP, $"{name} Coroutine stopped responding for {(int)(now - lastHeartbeat)} seconds...");
            }
        }

        private bool playerDataSent = false;
        private int avatarSnapshotRetries;
        private float nextAvatarSnapshotRetry;

        // Send the local player position about 30/sec
        IEnumerator PlayerTickThread() {
            float time = Time.time; // Local on purpose, the time field belongs to the watchdog timer in Update
            while(!threadCancel.Token.IsCancellationRequested) {
                playerTickThreadTime = Time.unscaledTime; // Unscaled, the watchdog compares against unscaled time

                float wait = 1f / Config.PLAYER_TICK_RATE;
                if (wait > Time.unscaledTime - time) wait -= Time.unscaledTime - time;
                if (wait > 0) yield return new WaitForSeconds(wait);
                time = Time.unscaledTime;

                if(ModManager.clientInstance.netclient.ClientId <= 0) continue;
                if(!ModManager.clientInstance.allowTransmission) continue;
                if(LevelInfo.IsLoading()) continue;
                if(threadCancel.Token.IsCancellationRequested) yield break;

                try {
                    if(syncData.myPlayerData == null) syncData.myPlayerData = new PlayerNetworkData();
                    if(Player.local != null && Player.currentCreature != null) {
                        if(syncData.myPlayerData.creature != Player.currentCreature) {
                            syncData.myPlayerData.clientId = ModManager.clientInstance.netclient.ClientId;

                            syncData.myPlayerData.height = Player.currentCreature.GetHeight();
                            syncData.myPlayerData.creatureId = Player.currentCreature.creatureId;

                            syncData.myPlayerData.position = Player.currentCreature.transform.position;
                            syncData.myPlayerData.rotationY = Player.local.head.transform.eulerAngles.y;

                            syncData.myPlayerData.ethnicGroup = Player.currentCreature.currentEthnicGroup?.id ?? "";

                            syncData.myPlayerData.uniqueId = SystemInfo.deviceUniqueIdentifier;

                            CreatureEquipment.Read(syncData.myPlayerData);
                            syncData.myPlayerData.creature = Player.currentCreature;
                            syncData.myPlayerData.avatarGeneration++;
                            avatarSnapshotRetries = 2;
                            nextAvatarSnapshotRetry = Time.unscaledTime + forceResendTime;
                            SendAvatarSnapshot();

                            SendModListToServer();

                            localPlayer = Player.currentCreature.gameObject.GetElseAddComponent<NetworkLocalPlayer>();
                            localPlayer.SendHealthPacket();

                            SendMyPos(true);

                            playerDataSent = true;
                        } else {
                            SendMyPos(RetryAvatarSnapshot());
                        }
                    } else {
                        Log.Err("No player creature found.");
                    }
                } catch(Exception e) {
                    Log.Err(Defines.CLIENT, $"Error: {e}");
                }
            }
        }

        private void SendAvatarSnapshot() {
            var player = syncData.myPlayerData;
            new PlayerDataPacket(player, player.uniqueId).SendToServerReliable();
            new PlayerEquipmentPacket(player).SendToServerReliable();
        }

        private bool RetryAvatarSnapshot() {
            if(avatarSnapshotRetries <= 0 || Time.unscaledTime < nextAvatarSnapshotRetry) return false;

            SendAvatarSnapshot();
            localPlayer?.SendHealthPacket();
            avatarSnapshotRetries--;
            nextAvatarSnapshotRetry = Time.unscaledTime + forceResendTime;
            return true;
        }

        // Check item, creature and entity position about 10/sec
        IEnumerator BaseTickThread() {
            float nextTick = Time.unscaledTime;
            while(!threadCancel.Token.IsCancellationRequested) {
                baseTickThreadTime = Time.unscaledTime;

                nextTick += 1f / Config.BASE_TICK_RATE;
                float wait = nextTick - Time.unscaledTime;
                if(wait > 0) {
                    yield return new WaitForSecondsRealtime(wait);
                } else {
                    nextTick = Time.unscaledTime;
                    yield return null;
                }

                if(ModManager.clientInstance.netclient.ClientId <= 0) continue;
                if(!ModManager.clientInstance.allowTransmission) continue;
                if(LevelInfo.IsLoading()) continue;
                if(!playerDataSent) continue;
                if(threadCancel.Token.IsCancellationRequested) yield break;

                try {
                    SendMovedItems();
                    SendMovedCreatures();
                    SendMovedEntities();
                }catch(Exception e) {
                    Log.Err(Defines.CLIENT, $"Error: {e}");
                }
            }
        }

        private void SendModListToServer() {
            string[] modlist = ThunderRoad.ModManager.loadedMods.Select(m => m.Name).ToArray();
            new ModListPacket(modlist).SendToServerReliable();
        }

        public float synchronizationThreadWait = 1f;
        public bool skipRespawning = false;
        IEnumerator SynchronizationThread() {
            while(!threadCancel.Token.IsCancellationRequested) {
                SyncHeartbeat();
                
                if (ModManager.clientInstance.allowTransmission) {
                    if(!skipRespawning) {
                        if(ModManager.clientInstance.allowTransmission) yield return TryRespawningItems();
                        if(ModManager.clientInstance.allowTransmission) yield return TryRespawningCreatures();
                    }

                    if(ModManager.clientInstance.allowTransmission) yield return CheckUnsynchedItems();
                    if(ModManager.clientInstance.allowTransmission) yield return CheckUnsynchedCreatures();

                    if(ModManager.clientInstance.allowTransmission) yield return TryRespawningPlayers();

                    if(ModManager.clientInstance.allowTransmission) yield return CheckEntities();

                    //if(ModLoader._EnableVoiceChat && ModLoader._EnableProximityChat) yield return UpdateProximityChat();
                    synchronizationThreadWait = 1f;
                } else {
                    synchronizationThreadWait = 3f;
                }
                
                skipRespawning = false;
                
                while(synchronizationThreadWait > 0f) {
                    yield return null;
                    synchronizationThreadWait -= Time.unscaledDeltaTime;
                }
            }
        }

        // The sync passes can take a while with many objects, this keeps the watchdog from restarting them meanwhile
        private void SyncHeartbeat() {
            synchronizationThreadTime = Time.unscaledTime;
        }

        internal static void PrintAreaStuff(string part) {
            #if FULL_DEBUG
            Dispatcher.Enqueue(() => {
                int cnt_i = 0;
                int cnt_c = 0;
                if(AreaManager.Instance != null) {
                    foreach(SpawnableArea area in AreaManager.Instance.CurrentTree) {
                        cnt_i += area.SpawnedArea.items.Count(item => item == null);
                        cnt_c += area.SpawnedArea.creatures.Count(creature => creature == null);
                    }
                }
                Log.Debug("Despawn " + part + " | I: " + cnt_i + " / C: " + cnt_c);
            });
            #else
            return;
            #endif
        }

        internal void Stop() {
            stopped = true;
            
            threadCancel.Cancel();
            StopAllCoroutines();

            foreach(PlayerNetworkData ps in syncData.players.Values.ToList()) {
                LeavePlayer(ps);
            }

            foreach(ItemNetworkData ind in syncData.items.Values.ToList()) {
                if(ind.networkItem != null) {
                    Destroy(ind.networkItem);
                }
            }
            foreach(CreatureNetworkData cnd in syncData.creatures.Values.ToList()) {
                if(cnd.networkCreature != null) {
                    cnd.SetOwnership(true);
                    Destroy(cnd.networkCreature);
                }
            }
            TextDisplay.ClearText();
            PaperUI.CloseAll();

            UpdateVoiceChatState();
        }

        /// <summary>
        /// Checking if the player has any unsynched items that the server needs to know about
        /// </summary>
        internal IEnumerator CheckUnsynchedItems() {
            List<Item> unsynced_items = GetUnsyncedItems();

            //Log.Debug(unfoundItemMode);
            foreach(Item item in unsynced_items) {
                SyncHeartbeat();
                if(item == null) continue;
                if(!item.enabled) continue;
                if(item.data == null) continue;
                if(item.isBrokenPiece) continue;
                if(item.GetComponent<PaperUI>() != null) continue; // Paper UI is only for this player

                if(item.holder != null && item.holder.parentItem != null) {
                    /*if(item.holder.parentItem.itemId.Equals("Quiver")) */
                    continue; // fix the duplication with quivers
                }

                if(Config.ignoredItems.Contains(item.data.id.ToLower())) continue;
                if(IsSkillCrystal(item)) continue;

                if(!Config.ignoredTypes.Contains(item.data.type)) {
                    SyncItemIfNotAlready(item);
                    
                    yield return waitForFixedUpdate;
                } else {
                    // Despawn all props until better syncing system, so we dont spam the other clients
                    //item.Despawn();
                }
            }

            // Shouldn't really be needed
            //List<ItemNetworkData> weird_stuff = syncData.items.Values.Where(ind => ind.networkedId > 0 && ind.clientsideId > 0 && ind.clientsideItem != null && ind.networkItem == null).ToList();
            //foreach(ItemNetworkData weird in weird_stuff) {
            //    Log.Debug(weird.dataId + " " + weird.clientsideId);
            //    weird.StartNetworking();
            //}
        }

        /// <summary>
        /// Tries to spawn or respawn items that are on the server but not in the clients game world
        /// </summary>
        internal IEnumerator TryRespawningItems() {
            // Plain fields first, the item checks go through the engine and only need to run for what is left
            List<ItemNetworkData> unspawned_items = syncData.items.Values.Where(ind => !ind.isSpawning
                                                                                    && ind.clientsideId <= 0
                                                                                    && (ind.clientsideItem == null || !ind.clientsideItem.enabled)
                                                                               ).ToList();

            foreach(ItemNetworkData ind in unspawned_items) {
                SyncHeartbeat();
                ind.clientsideItem = null;
                
                Spawner.TrySpawnItem(ind, false);

                yield return new WaitForSecondsRealtime(Config.LONG_WAIT_DELAY);
            }
        }

        private int unsynced_creature_skip = 0;
        /// <summary>
        /// Checking if the player has any unsynched creatures that the server needs to know about
        /// </summary>
        internal IEnumerator CheckUnsynchedCreatures() {
            // Creatures that are already synced or belong to other players
            HashSet<Creature> known_creatures = new HashSet<Creature>(syncData.creatures.Values.Select(cnd => cnd.creature)
                                                              .Concat(syncData.players.Values.Select(pnd => pnd.creature))
                                                              .Where(creature => creature != null));

            // Get all creatures that are not synched
            List<Creature> unsynced_creatures = Creature.allActive.Where(creature => (Player.currentCreature == null || !creature.Equals(Player.currentCreature)) // Check if creature is the player
                                                                                  && !known_creatures.Contains(creature)
                                                                                  ).ToList();

            if(unsynced_creature_skip > 2) {
                // Only looked up when it is needed, it goes over every creature
                List<CreatureNetworkData> not_spawned_creatures = syncData.creatures.Values.Where(cnd => !cnd.isSpawning
                                                                                                      && cnd.clientsideId <= 0
                                                                                                      && (cnd.creature == null || !cnd.creature.enabled)
                                                                                                 ).ToList();

                // If our game still has unspawned creatures, don't sync any new
                if(not_spawned_creatures.Count > 0) {
                    unsynced_creature_skip++;
                    yield break;
                }
            }
            unsynced_creature_skip = 0;

            foreach(Creature creature in unsynced_creatures) {
                SyncHeartbeat();
                if(creature == null) continue;
                if(creature.data == null) continue;

                SyncCreatureIfNotAlready(creature);
                
                yield return waitForEndOfFrame;
            }
        }

        /// <summary>
        /// Tries to spawn or respawn creatures that are on the server but not in the clients game world
        /// </summary>
        internal IEnumerator TryRespawningCreatures() {
            List<CreatureNetworkData> unspawned_creatures = syncData.creatures.Values.Where(cnd => !cnd.isSpawning
                                                                                                && cnd.networkedId > 0
                                                                                                && !cnd.awaitingDespawn
                                                                                                && (cnd.creature == null/* || !cnd.creature.enabled*/)
                                                                                           ).ToList();
            
            foreach(CreatureNetworkData cnd in unspawned_creatures) {
                SyncHeartbeat();
                cnd.creature = null;

                Spawner.TrySpawnCreature(cnd);

                yield return new WaitForSecondsRealtime(Config.LONG_WAIT_DELAY);
            }
        }

        private const float playerSpawnTimeout = 15f;
        private IEnumerator TryRespawningPlayers() {
            foreach(PlayerNetworkData pnd in syncData.players.Values.ToList()) {
                SyncHeartbeat();

                // Fallback in case the spawn coroutine died without calling back
                if(pnd.isSpawning && pnd.creature == null && Time.unscaledTime - pnd.spawnStartTime > playerSpawnTimeout) {
                    Log.Warn(Defines.CLIENT, $"Spawning Player {pnd.name} ({pnd.clientId}) timed out, trying again.");
                    pnd.spawnRequest++; // Throw the creature away if the old spawn still finishes
                    pnd.isSpawning = false;
                }

                if(pnd.creature == null && !pnd.isSpawning && pnd.receivedPos && pnd.HasAppearance) {
                    //Log.Warn(Defines.CLIENT, "Player despawned, trying to respawn!");
                    Spawner.TrySpawnPlayer(pnd);

                    yield return new WaitForSecondsRealtime(Config.LONG_WAIT_DELAY);
                }
            }
        }

        private IEnumerator CheckEntities() {
            HashSet<ThunderEntity> synced_entities = new HashSet<ThunderEntity>(syncData.entities.Values.Select(end => end.entity).Where(entity => entity != null));

            // Get all entities that are not synched
            List<ThunderEntity> unsynced_entities = ThunderEntity.allEntities.Where(entity => !(entity is Item) && !(entity is Creature) && !synced_entities.Contains(entity)).ToList();

            foreach(ThunderEntity entity in unsynced_entities) {
                SyncEntityIfNotAlready(entity);
            }
            yield break;
        }

        /// <summary>
        /// Returns all active items that aren't known to the sync data yet
        /// </summary>
        private List<Item> GetUnsyncedItems() {
            HashSet<Item> synced_items = new HashSet<Item>(syncData.items.Values.Select(ind => ind.clientsideItem).Where(item => item != null));
            return Item.allActive.Where(item => !synced_items.Contains(item)).ToList();
        }


        private const float forceResendTime = 5f;
        private float lastPosSent = 0;
        private float lastHandPoseSentLeft = 0;
        private float lastHandPoseSentRight = 0;

        // Has to go through the Dispatcher, even though the player tick coroutine is already on the main thread:
        // The Dispatcher runs inside the games update loop, coroutines only resume after all Updates are done.
        // Reading the ragdoll at that point made the other players only see the hands move.
        internal void SendMyPos(bool force = false) {
            var player = syncData.myPlayerData;
            Creature creature = player.creature;
            int generation = player.avatarGeneration;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != this || ModManager.clientInstance?.allowTransmission != true ||
                   creature == null || Player.currentCreature != creature || player.creature != creature ||
                   !player.HasAvatar(generation) || LevelInfo.IsLoading()) return;

                SendMyRagdollPosition(force);
                CheckHandPoses();
                SendMyHandPose(Player.currentCreature.handLeft, Side.Left, force);
                SendMyHandPose(Player.currentCreature.handRight, Side.Right, force);
            });
        }
        
        internal void CheckHandPoses() {
            if ( Player.currentCreature.handLeft.poser.targetHandPoseId != localPlayer.leftTargetHandPoseId
              || Player.currentCreature.handLeft.poser.defaultHandPoseId != localPlayer.leftDefaultHandPoseId) {
                
                new HandPosePacket(syncData.myPlayerData, Side.Left);
                
                localPlayer.leftTargetHandPoseId = Player.currentCreature.handLeft.poser.targetHandPoseId;
                localPlayer.leftDefaultHandPoseId = Player.currentCreature.handLeft.poser.defaultHandPoseId;
            }
            if ( Player.currentCreature.handRight.poser.targetHandPoseId != localPlayer.rightTargetHandPoseId
              || Player.currentCreature.handRight.poser.defaultHandPoseId != localPlayer.rightDefaultHandPoseId) {

                new HandPosePacket(syncData.myPlayerData, Side.Right);

                localPlayer.rightTargetHandPoseId = Player.currentCreature.handRight.poser.targetHandPoseId;
                localPlayer.rightDefaultHandPoseId = Player.currentCreature.handRight.poser.defaultHandPoseId;
            }
        }

        private void SendMyRagdollPosition(bool force) {
            if(Time.unscaledTime - lastPosSent > forceResendTime) force = true;
            if(!force && !SyncFunc.hasPlayerMoved()) return;

            lastPosSent = Time.unscaledTime;

            syncData.myPlayerData.UpdatePositionFromCreature();
            if(Config.PLAYER_FULL_BODY_SYNCING) {
                new PlayerRagdollPacket(syncData.myPlayerData).SendToServerUnreliable();
                if(Config.LOG_RAGDOLL_DEBUGGING) NetworkCreature.RagdollDebug("send", $"Sent ragdoll, {(syncData.myPlayerData.ragdollPositions != null ? syncData.myPlayerData.ragdollPositions.Length : -1)} parts"); // RAGDOLL-DEBUG
            } else {
                new PlayerPositionPacket(syncData.myPlayerData).SendToServerUnreliable();
            }
        }

        private void SendMyHandPose(RagdollHand hand, Side side, bool force) {
            if(hand == null || hand.poser == null) return;
            if(hand.grabbedHandle != null) { // Grip state/held items are synced separately
                // Forget the last pose, so the first pose after letting go always gets sent
                if(side == Side.Left) syncData.myPlayerData.lastSentHandWeightsLeft = null;
                else syncData.myPlayerData.lastSentHandWeightsRight = null;
                return;
            }
            
            // Hand poses are sent unreliable, so resend them every now and then in case one got lost
            float lastSent = side == Side.Left ? lastHandPoseSentLeft : lastHandPoseSentRight;
            if(Time.unscaledTime - lastSent > forceResendTime) force = true;

            float[] lastSentWeights = side == Side.Left ? syncData.myPlayerData.lastSentHandWeightsLeft : syncData.myPlayerData.lastSentHandWeightsRight;
            if(!force && !SyncFunc.hasHandPoseChanged(hand, lastSentWeights)) return;

            lastSentWeights = new float[] { hand.poser.thumbCloseWeight, hand.poser.indexCloseWeight, hand.poser.middleCloseWeight, hand.poser.ringCloseWeight, hand.poser.littleCloseWeight };
            if(side == Side.Left) {
                syncData.myPlayerData.lastSentHandWeightsLeft = lastSentWeights;
                lastHandPoseSentLeft = Time.unscaledTime;
            } else {
                syncData.myPlayerData.lastSentHandWeightsRight = lastSentWeights;
                lastHandPoseSentRight = Time.unscaledTime;
            }
            
            new HandPositionPacket(syncData.myPlayerData, side).SendToServerUnreliable();
        }

        // The send loops run on every tick, so they go over the dictionaries directly.
        // Values.ToList() / ToArray() locks the whole dictionary and copies all entries twice, just to throw the copies away again.
        internal void SendMovedItems() {
            foreach(KeyValuePair<int, ItemNetworkData> entry in syncData.items) {
                ItemNetworkData ind = entry.Value;
                if(!ModManager.clientInstance.allowTransmission) continue;
                if(ind.networkedId <= 0) continue;
                NetworkItem networkItem = ind.networkItem; // Only once, the getter does Unity null checks on every access
                if(networkItem == null) continue;
                if(!networkItem.IsSending()) continue;
                networkItem.SyncSlidingGrips();

                networkItem.SendHeldStab();
                if(networkItem.SendPenetration() || SyncFunc.hasItemMoved(ind)) {
                    ind.UpdatePositionFromItem();
                    new ItemPositionPacket(ind).SendToServerUnreliable();
                }
            }
        }

        internal void SendMovedCreatures() {
            foreach(KeyValuePair<int, CreatureNetworkData> entry in syncData.creatures) {
                CreatureNetworkData cnd = entry.Value;
                if(!ModManager.clientInstance.allowTransmission) continue;
                if(cnd.networkedId <= 0) continue;
                NetworkCreature networkCreature = cnd.networkCreature;
                if(networkCreature == null) continue;
                if(!networkCreature.IsSending()) continue;

                // Stance and idle pose only change every few seconds, so just send them when they did
                if(cnd.creature != null) {
                    string stanceId, idlePoseId;
                    cnd.creature.ReadStance(out stanceId, out idlePoseId);
                    if(stanceId != cnd.stanceId || idlePoseId != cnd.idlePoseId) {
                        cnd.stanceId   = stanceId;
                        cnd.idlePoseId = idlePoseId;
                        new CreatureStancePacket(cnd).SendToServerReliable();
                    }
                }

                if(SyncFunc.hasCreatureMoved(cnd)) {
                    cnd.UpdatePositionFromCreature();
                    if(cnd.ragdollPositions != null) {
                        new CreatureRagdollPacket(cnd).SendToServerUnreliable();
                    } else {
                        new CreaturePositionPacket(cnd).SendToServerUnreliable();
                    }
                }
            }
        }

        internal void SendMovedEntities() {
            foreach(KeyValuePair<int, EntityNetworkData> entry in syncData.entities) {
                EntityNetworkData end = entry.Value;
                if(!ModManager.clientInstance.allowTransmission) continue;
                if(end.networkEntity == null) continue;
                if(end.entity == null) continue;
                if(end.clientsideId == 0) continue;

                if(SyncFunc.hasEntityMoved(end)) {
                    end.UpdatePositionFromEntity();
                    new EntityPositionPacket(end).SendToServerUnreliable();
                }
                end.networkEntity?.CheckChanges();
            }
        }

        internal void LeavePlayer(PlayerNetworkData ps) {
            if(ps == null) return;

            if(ps.creature != null) {
                Dispatcher.Enqueue(() => {
                    if(ps.creature == null) return;
                    // A merge that is still loaded would get unloaded by the game when the creature goes away, which fails for other players
                    if(ps.creature.mana != null) RemoteSpellMerge.UnloadMerge(ps.creature.mana);
                    Destroy(ps.creature.gameObject);
                });
            }
            
            ModManager.clientSync.syncData.players.TryRemove(ps.clientId, out _);
            voiceClient?.RemoveClient(ps.clientId);

            if(!stopped) Dispatcher.Enqueue(() => { UI.IngameModUI.currentUI?.RefreshPage(); });
        }

        internal void QueueAvatarUpdate(int id, int generation, Action<PlayerNetworkData> apply) {
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync == this && syncData.players.TryGetValue(id, out var player) && player.HasAvatar(generation)) {
                    apply(player);
                }
            });
        }

        internal void MovePlayer(PlayerNetworkData pnd) {
            if(pnd != null && pnd.creature != null) {
                if(pnd.networkCreature == null) pnd.StartNetworking();

                // Keeps the creature updating (NetworkCreature.ManagedUpdate). Set here, so it doesn't need its own queued action per packet
                pnd.creature.lastInteractionTime = Time.time;

                pnd.networkCreature.targetPos = pnd.position;
                pnd.networkCreature.targetRotation = pnd.rotationY;

                if(pnd.ragdollPositions == null) { // Old syncing
                    pnd.networkCreature.handLeftTargetPos = pnd.handLeftPos;
                    pnd.networkCreature.handLeftTargetRot = Quaternion.Euler(pnd.handLeftRot);

                    pnd.networkCreature.handRightTargetPos = pnd.handRightPos;
                    pnd.networkCreature.handRightTargetRot = Quaternion.Euler(pnd.handRightRot);
                
                    pnd.networkCreature.headTargetPos = pnd.headPos;
                    pnd.networkCreature.headTargetRot = Quaternion.Euler(pnd.headRot);
                } else {
                    pnd.networkCreature.SetRagdollInfo(pnd.ragdollPositions, pnd.ragdollRotations);
                    //pnd.networkCreature.ragdollPartsVelocity = pnd.ragdollVelocity;
                    //pnd.networkCreature.rotationVelocity = pnd.ragdollAngularVelocity.Select(v => v.ConvertToQuaternion()).ToArray();
                }
            }
        }

        internal List<Creature> waitingForSpawn = new List<Creature>();
        internal void SyncCreatureIfNotAlready(Creature creature) {
            if(ModManager.clientInstance == null) return;
            if(ModManager.clientSync == null) return;
            if(!ModManager.clientInstance.allowTransmission) return;
            if(waitingForSpawn.Contains(creature)) return;
            //if(!LevelInfo.IsInActiveArea(creature.transform.position)) return; // TODO: Might not be nessesary, this will just let the server know the creature is there, the client will decide if it only needs to remember or spawn it

            // Now we wait for the Creature to get a position so we dont spawn them at 0,0,0 and teleport them afterwards

            waitingForSpawn.Add(creature);
            StartCoroutine(WaitForCreature(creature));
        }

        private IEnumerator WaitForCreature(Creature creature) {
            do {
                yield return waitForCreaturePosition;
            } while(creature != null && creature.transform.position == Vector3.zero);

            waitingForSpawn.Remove(creature);
            if(creature == null) yield break;
            if(ModManager.clientInstance == null) yield break;

            #region Make sure its not already synced
            if(creature.GetComponent<NetworkCreature>() != null) yield break;
            if(creature.GetComponent<NetworkPlayerCreature>() != null) yield break;
            if(creature.GetComponent<NetworkLocalPlayer>() != null) yield break;

            string[] wardrobe = new string[0];
            Color[] colors = new Color[0];
            CreatureEquipment.Read(creature, ref colors, ref wardrobe);

            foreach(CreatureNetworkData cs in ModManager.clientSync.syncData.creatures.Values.ToList()) {
                if(cs.creature == creature) yield break; // If creature already exists, just exit
            }
            foreach(PlayerNetworkData playerSync in ModManager.clientSync.syncData.players.Values.ToList()) {
                if(playerSync.creature == creature) yield break;
            }
            if(Player.currentCreature != null && Player.currentCreature == creature) yield break;
            #endregion

            // Check if the creature aims for the player
            bool isPlayerTheTarget = creature.brain.currentTarget == null ? false : creature.brain.currentTarget == Player.currentCreature;

            string creatureEthnicGroup = "";
            if(creature.currentEthnicGroup != null)
                creatureEthnicGroup = creature.currentEthnicGroup.id;

            int currentCreatureId = ModManager.clientSync.syncData.currentClientCreatureId++;
            CreatureNetworkData cnd = new CreatureNetworkData() {
                creature = creature,
                clientsideId = currentCreatureId,

                clientTarget = isPlayerTheTarget ? ModManager.clientInstance.netclient.ClientId : 0, // If the player is the target, let the server know it

                creatureType = creature.creatureId,
                containerID = (creature.container != null ? creature.container.containerID : ""),
                factionId = (byte)creature.factionId,

                maxHealth = creature.maxHealth,
                health = creature.currentHealth,

                height = creature.GetHeight(),

                equipment = wardrobe,
                colors    = colors,

                ethnicGroup = creatureEthnicGroup,

                isSpawning = false,
            };
            cnd.UpdatePositionFromCreature();

            Log.Debug(Defines.CLIENT, $"Event: Creature {creature.creatureId} has been spawned.");

            ModManager.clientSync.syncData.creatures.TryAdd(-currentCreatureId, cnd);
            new CreatureSpawnPacket(cnd).SendToServerReliable();
        }

        internal void SyncEntityIfNotAlready(ThunderEntity entity) {
            if(ModManager.clientInstance == null) return;
            if(ModManager.clientSync == null) return;
            if(entity.GetComponent<NetworkEntity>() != null) return;
            if(!ModManager.clientInstance.allowTransmission) return;
            if(!LevelInfo.IsInActiveArea(entity.transform.position)) return;

            NetworkEntity ne = entity.gameObject.AddComponent<NetworkEntity>();
        }
        
        /// <summary>
         /// Skill crystals and shards stay local, every player collects their own.
         /// With the same level seed they spawn at the same spot for everyone.
         /// </summary>
         private static bool IsSkillCrystal(Item item) {
             return item.data?.type == ItemData.Type.Crystal || item.GetComponent<SkillTreeCrystal>() != null || item.GetComponent<SkillTreeShard>() != null;
         }

        internal void SyncItemIfNotAlready(Item item, bool projectileOnly = false) {
            if(item == null) return;
            if(item.data == null) return;
            ItemMagicProjectile projectile = item.GetComponentInChildren<ItemMagicProjectile>(true);
            if(ModManager.clientInstance == null) return;
            if(ModManager.clientSync == null) return;
            if(!ModManager.clientInstance.allowTransmission) return;
            if(Config.ignoredTypes.Contains(item.data.type)) return;

            if(projectileOnly) {
                if(projectile == null || !item.isActiveAndEnabled) return;
                if(item.holder != null && item.holder.parentItem != null) return;
                if(Config.ignoredItems.Contains(item.data.id.ToLower())) return;
            }
            if(projectile != null) {
                if(!projectile.alive) return;
                if(localProjectiles.TryGetValue(item, out ItemNetworkData existing) && existing.localSpawnTime == item.spawnTime) return;
            }
            if(!Item.allActive.Contains(item)) return;
            if(item.GetComponent<NetworkItem>() != null) return;
            if(item.GetComponent<PaperUI>() != null) return; // Paper UI is only for this player
            if(item.isBrokenPiece) return;
            if(IsSkillCrystal(item)) return;
            if(!LevelInfo.IsInActiveArea(item.transform.position)) return;

            // The shop stock comes from the player that loaded the level first. Our shop puts the same stock (synced save) out again, which would double it.
            // Despawning takes it out of our stock, the synced copies belong to the shopkeeper as well and get stored back into it when leaving the level.
            if(item.owner == Item.Owner.Shopkeeper && ModManager.clientInstance.levelItemsFromServer && Config.DESPAWN_LOCAL_ITEMS_ON_LEVEL_LOAD) {
                Log.Debug(Defines.CLIENT, $"Despawning our copy of shop item {item.data.id}, the shop stock comes from the server.");
                item.Despawn();
                return;
            }

            //foreach(ItemNetworkData sync in ModManager.clientSync.syncData.items.Values) {
            //    if(item.Equals(sync.clientsideItem)) {
            //        return;
            //    }
            //}

            ItemNetworkData itemSync = new ItemNetworkData() {
                dataId = projectile?.imbueSpellCastCharge?.id ?? item.data.id,
                category = item.data.type,
                clientsideItem = item,
                isMagicProjectile = projectile != null,
                localSpawnTime = item.spawnTime,
                position = item.transform.position,
                rotation = item.transform.eulerAngles
            };
            
            itemSync.useFireStaffEffect = ItemSpawnPacket.UsesFireStaffEffect(projectile);
            itemSync.ReadValue();

            ItemNetworkData foundItem = SyncFunc.DoesItemAlreadyExist(itemSync, ModManager.clientSync.syncData.items);
            if(foundItem != null) { // Item already exists in the world / spawned by server
                bool keep = true;
                if(foundItem.clientsideItem != null) { // The item is already spawned
                    keep = false;
                }else if(foundItem.isSpawning) { // The item is already preparing to spawn
                    keep = false;
                }
                
                if(!keep) { // If the item shouldnt be kept, just despawn it, otherwise mark it as the item thats spawned
                    item.Despawn();
                } else {
                    foundItem.clientsideItem = item;

                    foundItem.StartNetworking();
                }

                return;
            }

            itemSync.clientsideId = Interlocked.Increment(ref ModManager.clientSync.syncData.currentClientItemId);


            Log.Debug(Defines.CLIENT, $"Found new item {item.data.id} ({itemSync.clientsideId}) - Trying to sync...");

            ModManager.clientSync.syncData.items.TryAdd(-itemSync.clientsideId, itemSync);
            if(itemSync.isMagicProjectile) {
                localProjectiles.Remove(item);
                localProjectiles.Add(item, itemSync);
            }

            ItemSpawnPacket.Create(itemSync, projectile).SendToServerReliable();
        }

        internal static void EquipItemsForCreature(int id, ItemHolderType holderType) {
            foreach(ItemNetworkData ind in ModManager.clientSync.syncData.items.Values.ToList()) {
                if(ind.holdingStates == null) continue;
                if(ind.holdingStates.Any(state => state != null && state.holderNetworkId == id && state.holderType == holderType)) {
                    ind.UpdateHoldState();
                }
            }
        }

        internal void QueueItemGripUpdate(int itemId, ItemHoldingState[] states) {
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != this || !syncData.items.TryGetValue(itemId, out var item)) return;
                item.holdingStates = states;
                item.UpdateHoldState();
            });
        }

        /// <summary>
        /// Despawns the items of our copy of the level, the server sends its own (see Config.DESPAWN_LOCAL_ITEMS_ON_LEVEL_LOAD).
        /// Items of the local player are kept, they get synced as usual.
        /// </summary>
        internal void DespawnLocalLevelItems() {
            int count = 0;
            foreach(Item item in Item.allActive.ToList()) {
                if(item == null || item.data == null) continue;
                if(item.GetComponent<NetworkItem>() != null) continue; // Already synced
                if(item.GetComponent<PaperUI>() != null) continue; // Paper UI is only for this player
                if(IsSkillCrystal(item)) continue; // Stay local, every player collects their own
                if(Config.ignoredTypes.Contains(item.data.type)) continue;
                if(Config.ignoredItems.Contains(item.data.id.ToLower())) continue;
                if(IsLocalPlayerItem(item)) continue;

                try {
                    item.Despawn();
                    count++;
                } catch(Exception e) {
                    Log.Err(Defines.CLIENT, e);
                }
            }
            Log.Debug(Defines.CLIENT, $"Despawned {count} local level items, the server already has the items of this level.");
        }

        // Held, equipped or stored in something the player carries (quiver, holster)
        private static bool IsLocalPlayerItem(Item item) {
            Creature player = Player.currentCreature;
            for(int depth = 0; item != null && depth < 8; depth++) {
                if(item.handlers != null && item.handlers.Any(hand => hand != null && hand.creature == player)) return true;
                if(item.isTelekinesisGrabbed) return true;
                if(item.holder == null) return false;
                if(item.holder.creature != null) return item.holder.creature == player || item.holder.creature.isPlayer;
                item = item.holder.parentItem; // Something in a quiver, check the quiver
            }
            return false;
        }

        internal void CleanCollidingItems() {
            int i = 0;

            List<ItemNetworkData> known_items = syncData.items.Values.ToList();
            List<Item> unsynced_items = GetUnsyncedItems();
            foreach(Item item in unsynced_items) {
                if(item == null || IsSkillCrystal(item)) continue;
                if(item.GetComponent<PaperUI>() != null) continue;
                //float range = SyncFunc.getCloneDistance(item.itemId);
                foreach(ItemNetworkData ind in known_items) {
                    if(item.transform.position.CloserThan(ind.position, 5f)) {
                        i++;
                        try {
                            item.Despawn();
                        }catch(Exception ex) {
                            Log.Err(Defines.CLIENT, ex);
                        }
                        break;
                    }
                }
            }

            Log.Debug(Defines.CLIENT, $"Despawned {i} items that would collide with the server items.");
        }

        internal IEnumerator UpdateProximityChat() {
            if(voiceClient == null) yield break;

            float vol = ModLoader._VoiceChatVolume;
            vol = Mathf.Clamp(vol, 0, 1);

            voiceClient.SetVolume(vol);
            voiceClient.SetProximity(ModLoader._EnableProximityChat);

            UpdateVoiceChatState();

            yield break;
        }

        internal UnityVoiceClient voiceClient = null;
        public void UpdateVoiceChatState() {
            if(!threadCancel.IsCancellationRequested && ModLoader._EnableVoiceChat && MicrophonePermission.IsGranted && (syncData.server_config == null || syncData.server_config.allow_voicechat)) {
                if(voiceClient == null) {
                    voiceClient = new UnityVoiceClient(ModManager.clientInstance.netclient, null, true);
                    voiceClient.SetRecordingThreshold(RecordingThreshold);
                    voiceClient.SetInputDevice(ModLoader.currentRecordingDevice);
                    voiceClient.Start();
                    voiceClient.OnTalkingStateChanged += OnVoiceTalkingStateChanged;
                    
                    Dispatcher.Enqueue(() => {
                        OnTalkingStateChanged(false);
                    });

                    Log.Debug(Defines.CLIENT, $"Started voice chat client with input {ModLoader.currentRecordingDevice}.");
                }
            } else {
                StopVoiceClient();
            }
        }

        private void StopVoiceClient() {
            if(voiceClient == null) return;

            voiceClient.OnTalkingStateChanged -= OnVoiceTalkingStateChanged;
            if(microphoneIcon != null) {
                Destroy(microphoneIcon.canvas.gameObject); // The whole little canvas on the wrist
                microphoneIcon = null;
            }
            voiceClient.Stop();
            voiceClient = null;
            microphoneMuted = false;
            Log.Debug(Defines.CLIENT, "Stopped voice chat client.");
        }

        // The voice client might raise this outside the main thread, so move it over before touching any GameObjects
        private void OnVoiceTalkingStateChanged(bool talking) {
            Dispatcher.Enqueue(() => {
                OnTalkingStateChanged(talking);
            });
        }

        private static Sprite microphoneSprite;
        private Image microphoneIcon;
        private void OnTalkingStateChanged(bool talking) {
            if(voiceClient == null) return; // Voice chat got stopped while this was queued
            if(microphoneIcon == null) {
                if(Player.local == null) return;
                LoadMicrophoneIcon();

                microphoneIcon = CreateMicrophoneButton();
            }
            
            microphoneIcon.color = microphoneMuted ? microphoneMutedColor : (talking ? Color.green : Color.red);
        }

        #region Microphone mute
        // Temporary mute, toggled by touching the microphone icon on the left wrist with the right index finger
        internal bool microphoneMuted = false;
        private static readonly Color microphoneMutedColor = new Color(0.35f, 0.35f, 0.35f);

        // While muted nothing is loud enough to be sent (and the talking state stays off)
        internal float RecordingThreshold {
            get { return microphoneMuted ? float.MaxValue : ModLoader._RecordingCutoffVolume; }
        }

        internal void UpdateRecordingThreshold() {
            voiceClient?.SetRecordingThreshold(RecordingThreshold);
        }

        internal void SetMicrophoneMuted(bool muted) {
            microphoneMuted = muted;
            UpdateRecordingThreshold();
            if(microphoneIcon != null) microphoneIcon.color = muted ? microphoneMutedColor : Color.red; // Not talking right after a toggle

            Log.Info(Defines.CLIENT, muted ? "Microphone muted." : "Microphone unmuted.");
        }

        /// <summary>
        /// Small canvas on the left wrist with the microphone as a button, set up like the book UI (UI layer, pointer camera),
        /// so it can be clicked with the UI pointer to mute / unmute
        /// </summary>
        private Image CreateMicrophoneButton() {
            GameObject canvasObj = new GameObject("MicrophoneButton", typeof(RectTransform));
            canvasObj.transform.SetParent(Player.local.handLeft.ragdollHand.wristStats.baseTransform, false);

            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            GraphicRaycaster raycaster = canvasObj.AddComponent<GraphicRaycaster>();
            raycaster.ignoreReversedGraphics = false; // The wrist turns around, it should be clickable either way

            RectTransform rect = (RectTransform) canvasObj.transform;
            rect.sizeDelta = new Vector2(100, 100);
            rect.localPosition = new Vector3(0.011f, -0.01f, -0.005f);
            rect.localEulerAngles = new Vector3(0, 0, 15);
            rect.localScale = Vector3.one * 0.000128f; // 100 units = 1.28cm, same size the icon had before

            GameObject buttonObj = new GameObject("Button", typeof(RectTransform));
            buttonObj.transform.SetParent(canvasObj.transform, false);
            RectTransform buttonRect = (RectTransform) buttonObj.transform;
            buttonRect.anchorMin = Vector2.zero;
            buttonRect.anchorMax = Vector2.one;
            buttonRect.sizeDelta = Vector2.zero;

            Image image = buttonObj.AddComponent<Image>();
            if(microphoneSprite) image.sprite = microphoneSprite;
            image.preserveAspect = true;

            Button button = buttonObj.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None; // The color shows talking / muted
            button.onClick.AddListener(() => SetMicrophoneMuted(!microphoneMuted));

            // Same as the book UI, otherwise the pointer doesn't interact with it
            canvasObj.layer = 5;
            buttonObj.layer = 5;
            ThunderRoad.PointerInputModule.SetUICameraToAllCanvas();

            return image;
        }
        #endregion

        // Read the microphone texture from dll bytes
        private static void LoadMicrophoneIcon() {
            if (microphoneSprite == null) {
                try {
                    Texture2D tex2d = new Texture2D(2, 2);
                    //tex2d.LoadImage(Properties.Resources.Microphone);
                    tex2d.LoadImage(AMPResources.microphone);

                    microphoneSprite = Sprite.Create(tex2d, new Rect(0, 0, tex2d.width, tex2d.height), Vector2.one / 2);
                    return;
                } catch (Exception) { }

                microphoneSprite = Sprite.Create(new Texture2D(512, 512), new Rect(0, 0, 512, 512), Vector2.one / 2);
            }
        }

        void OnDestroy() {
            StopVoiceClient();
            threadCancel.Dispose();
        }
    }
}
