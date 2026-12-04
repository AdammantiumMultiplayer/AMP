using AMP.Data;
using AMP.Datatypes;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.GameInteraction.Components;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using System.Collections.Concurrent;
using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Helper {
    internal class SyncFunc {

        /// <summary>
        /// Check if the same item is already there, so we don't spawn it twice
        /// </summary>
        /// <param name="new_item">Item to check</param>
        /// <param name="items">Currently known items. Takes the dictionary itself, so not every check has to copy all of its values into a list first</param>
        /// <returns>ID of the found item</returns>
        internal static ItemNetworkData DoesItemAlreadyExist(ItemNetworkData new_item, ConcurrentDictionary<int, ItemNetworkData> items) {
            if(new_item.isMagicProjectile || new_item.isNpcBowArrow) return null;
            if(new_item.dataId == MeteorVisuals.ItemId) return null;
            float dist = getCloneDistance(new_item.dataId);

            if(new_item.useFireStaffEffect) return null;
            ItemNetworkData found_item = null;
            float distance = float.MaxValue;
            foreach(KeyValuePair<int, ItemNetworkData> entry in items) {
                ItemNetworkData item = entry.Value;
                if(item.useFireStaffEffect || item.isNpcBowArrow) continue;
                if(item.dataId.Equals(new_item.dataId)) {
                    if(item.isMagicProjectile) continue;
                    if(item.position.CloserThan(new_item.position, dist)) {
                        float this_distance = item.position.Distance(new_item.position);
                        if(this_distance < distance) {
                            distance = this_distance;
                            found_item = item;
                        }
                    }
                }
            }

            return found_item;
        }

        /// <summary>
        /// Check if a creature is already close to it and still alive
        /// </summary>
        /// <param name="new_creature">Creature to check</param>
        /// <param name="creatures">Currently known creatures</param>
        /// <returns>ID of the found creature</returns>
        internal static CreatureNetworkData DoesCreatureAlreadyExist(CreatureNetworkData new_creature, ConcurrentDictionary<int, CreatureNetworkData> creatures) {
            float dist = 1f;
            if(new_creature.creatureType == "Shopkeeper") dist = 50f;

            CreatureNetworkData found_creature = null;
            float distance = float.MaxValue;
            foreach(KeyValuePair<int, CreatureNetworkData> entry in creatures) {
                CreatureNetworkData creature = entry.Value;
                if(creature.health <= 0) continue;
                if(creature.position.CloserThan(new_creature.position, dist)) {
                    float this_distance = creature.position.Distance(new_creature.position);
                    if(this_distance < distance) {
                        distance = this_distance;
                        found_creature = creature;
                    }
                }
            }

            return found_creature;
        }

        internal static float getCloneDistance(string itemId) {
            float dist = Config.MEDIUM_ITEM_CLONE_MAX_DISTANCE;

            switch(itemId.ToLower()) {
                case "arrow":
                case "jugpart":
                case "potterypartsmall":
                case "barrelpart":
                    dist = Config.SMALL_ITEM_CLONE_MAX_DISTANCE;
                    break;

                case "barrel1":
                case "barrel2":
                case "bucket1":
                case "wheelbarrowassembly_01":
                case "cart_01_forsaken":
                case "cart_01":
                case "cart_02":
                case "cart_03":
                case "bench2m":
                case "shoebench":
                case "workbench1":
                case "table1":
                case "table2":
                case "table4m":
                case "crate":
                case "crateopen1":
                case "crateopen2":
                case "sack01":
                case "pottery_01":
                case "pottery_02":
                case "pottery_03":
                case "pottery_04":
                case "pottery_05":
                case "pottery_06":
                case "pottery_07":
                case "stool1":
                case "chair1":
                case "wickerbasket_01":
                case "wickerbasket_02":
                case "wickerbasket_03":
                case "wickerbasket_04":
                case "wickerbasket_05":
                case "wickerbaskettop":
                case "batteringram":
                case "dalglantern_01":
                case "spikes1":
                case "chandelier_small":
                case "lantern_01":
                case "pine_tree":
                case "woodstump_01":
                case "woodstump_02":
                case "woodstump_03":
                case "woodstump_04":
                    dist = Config.BIG_ITEM_CLONE_MAX_DISTANCE;
                    break;
                    
                case "cranecrate":
                case "chandelier":
                    dist = 50; //50m should be enough
                    break;

                default:
                    // Log.Warn(itemId);
                    break;
            }

            return dist;
        }

        internal static Item DoesItemAlreadyExist(ItemNetworkData new_item, List<Item> items) {
            if(new_item.useFireStaffEffect) return null;
            float dist = getCloneDistance(new_item.dataId);

            Item found_item = null;
            float distance = float.MaxValue;
            foreach(Item item in items) {
                if(item.transform.position.CloserThan(new_item.position, dist)) {
                    if(item.itemId.Equals(new_item.dataId)) {
                        if(item.GetComponent<PaperUI>() != null) continue; // Local paper UI, never match it with a server item
                        float this_distance = item.transform.position.Distance(new_item.position);
                        if(this_distance < distance) {
                            distance = this_distance;
                            found_item = item;
                        }
                    }
                }
            }

            return found_item;
        }

        internal static bool hasItemMoved(ItemNetworkData item) {
            if(item.clientsideItem == null) return false;
            if(item.clientsideItem.holder != null) return false;
            if(item.clientsideItem.mainHandler != null) return false;

            if(!item.position.CloserThan(item.clientsideItem.transform.position, Config.REQUIRED_MOVE_DISTANCE)) {
                return true;
            } else if(!item.rotation.CloserThan(item.clientsideItem.transform.eulerAngles, Config.REQUIRED_ROTATION_DISTANCE)) {
                return true;
            } else if(!item.velocity.CloserThan(item.clientsideItem.physicBody.velocity, Config.REQUIRED_MOVE_DISTANCE)) {
                return true;
            } else if(!item.angularVelocity.CloserThan(item.clientsideItem.physicBody.angularVelocity, Config.REQUIRED_MOVE_DISTANCE)) {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Checks if a ragdoll pose changed enough to be sent again, compared to the last sent one.
        /// Positions are summed up (every second bone), rotations are checked per bone, so turning a hand in place gets synced as well.
        /// </summary>
        private static bool hasRagdollChanged(Vector3[] positions, Quaternion[] rotations, Vector3[] lastPositions, Quaternion[] lastRotations) {
            if(lastPositions == null || lastRotations == null) return true;
            if(positions.Length != lastPositions.Length || rotations.Length != lastRotations.Length) return true; // Parts changed (sliced off), send the new pose

            float distance = 0f;
            for(int i = 0; i < positions.Length; i += 2) {
                distance += positions[i].Distance(lastPositions[i]);
            }
            if(distance > Config.REQUIRED_RAGDOLL_MOVE_DISTANCE) return true;

            for(int i = 0; i < rotations.Length; i++) {
                if(Quaternion.Angle(rotations[i], lastRotations[i]) > Config.REQUIRED_RAGDOLL_ROTATION_DISTANCE) return true;
            }
            return false;
        }

        // Only used on the main thread (tick coroutines / dispatcher), so one set of buffers is enough
        private static Vector3[] poseCheckPositions;
        private static Quaternion[] poseCheckRotations;

        internal static bool hasCreatureMoved(CreatureNetworkData creature) {
            if(creature.creature == null) return false;

            if(creature.creature.IsRagdolled()) {
                creature.creature.ReadRagdollPose(ref poseCheckPositions, ref poseCheckRotations, readMeshBones: true);

                return hasRagdollChanged(poseCheckPositions, poseCheckRotations, creature.ragdollPositions, creature.ragdollRotations);
            } else {
                if(!creature.position.CloserThan(creature.creature.transform.position, Config.REQUIRED_MOVE_DISTANCE)) {
                    return true;
                } else if(Mathf.Abs(creature.rotationY - creature.creature.transform.eulerAngles.y) > Config.REQUIRED_ROTATION_DISTANCE) {
                    return true;
                }/* else if(!creature.velocity.Approximately(creature.clientsideCreature.locomotion.rb.velocity, Config.REQUIRED_MOVE_DISTANCE)) {
                    return true;
                }*/
            }

            return false;
        }

        internal static bool hasEntityMoved(EntityNetworkData end) {
            if(end.entity == null) return false;

            if(!end.position.CloserThan(end.entity.transform.position, Config.REQUIRED_MOVE_DISTANCE)) {
                return true;
            } else if(!end.rotation.CloserThan(end.entity.transform.eulerAngles, Config.REQUIRED_ROTATION_DISTANCE)) {
                return true;
            }

            return false;
        }

        internal static bool hasPlayerMoved() {
            if(Player.currentCreature == null) return false;
            if(ModManager.clientSync == null) return false;
            if(ModManager.clientSync.syncData == null) return false;

            PlayerNetworkData playerSync = ModManager.clientSync.syncData.myPlayerData;
            
            if(Config.PLAYER_FULL_BODY_SYNCING) {
                playerSync.creature.ReadRagdollPose(ref poseCheckPositions, ref poseCheckRotations, animJawBone: true);

                return hasRagdollChanged(poseCheckPositions, poseCheckRotations, playerSync.ragdollPositions, playerSync.ragdollRotations);
            } else {
                if(!Player.currentCreature.transform.position.CloserThan(playerSync.position, Config.REQUIRED_PLAYER_MOVE_DISTANCE)) { return true; }
                //if(Mathf.Abs(Player.local.transform.eulerAngles.y - playerSync.playerRot) > REQUIRED_ROTATION_DISTANCE) return true;
                if(!Player.currentCreature.ragdoll.ik.handLeftTarget.position.CloserThan(playerSync.handLeftPos + playerSync.position, Config.REQUIRED_PLAYER_MOVE_DISTANCE)) { return true; }
                if(!Player.currentCreature.ragdoll.ik.handRightTarget.position.CloserThan(playerSync.handRightPos + playerSync.position, Config.REQUIRED_PLAYER_MOVE_DISTANCE)) { return true; }
                //if(Mathf.Abs(Player.currentCreature.ragdoll.headPart.transform.eulerAngles.y - playerSync.playerRot) > Config.REQUIRED_ROTATION_DISTANCE) { return true; }
            }
            return false;
        }

        internal static bool hasHandPoseChanged(RagdollHand hand, float[] lastSentWeights) {
            if(hand == null || hand.poser == null) return false;
            if(lastSentWeights == null) return true;

            return Mathf.Abs(hand.poser.thumbCloseWeight  - lastSentWeights[0]) > Config.REQUIRED_HAND_POSE_CHANGE
                || Mathf.Abs(hand.poser.indexCloseWeight  - lastSentWeights[1]) > Config.REQUIRED_HAND_POSE_CHANGE
                || Mathf.Abs(hand.poser.middleCloseWeight - lastSentWeights[2]) > Config.REQUIRED_HAND_POSE_CHANGE
                || Mathf.Abs(hand.poser.ringCloseWeight   - lastSentWeights[3]) > Config.REQUIRED_HAND_POSE_CHANGE
                || Mathf.Abs(hand.poser.littleCloseWeight - lastSentWeights[4]) > Config.REQUIRED_HAND_POSE_CHANGE;
        }

        internal static bool GetCreature(Creature creature, out ItemHolderType holderType, out int networkId) {
            holderType = ItemHolderType.NONE;
            networkId = -1;
            if(creature == null) return false;


            NetworkLocalPlayer nlp = creature.GetComponent<NetworkLocalPlayer>();
            if(nlp != null) {
                networkId = ModManager.clientInstance.netclient.ClientId;
                holderType = ItemHolderType.PLAYER;
                return true;
            } else {
                NetworkCreature networkCreature = creature.GetComponent<NetworkCreature>();
                if(networkCreature != null && networkCreature.creatureNetworkData != null) {
                    networkId = networkCreature.creatureNetworkData.networkedId;
                    holderType = ItemHolderType.CREATURE;
                    return true;
                }
            }

            return false;
        }

        internal static Creature GetCreature(ItemHolderType holderType, int networkId, bool includePlayer = false) {
            switch(holderType) {
                case ItemHolderType.PLAYER:
                    if(ModManager.clientSync.syncData.players.ContainsKey(networkId)) {
                        return ModManager.clientSync.syncData.players[networkId].creature;
                    }
                    if(includePlayer && networkId == ModManager.clientSync.syncData.myPlayerData.clientId) {
                        return Player.currentCreature;
                    }
                    break;
                case ItemHolderType.CREATURE:
                    if(ModManager.clientSync.syncData.creatures.ContainsKey(networkId)) {
                        return ModManager.clientSync.syncData.creatures[networkId].creature;
                    }
                    break;

                default: break;
            }
            return null;
        }

    }

}
