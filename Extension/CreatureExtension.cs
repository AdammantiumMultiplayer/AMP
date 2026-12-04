using AMP.Data;
using AMP.Datatypes;
using AMP.Logging;
using AMP.Network.Helper;
using System;
using System.Collections.Generic;
using System.Linq;
using ThunderRoad;
using UnityEngine;

namespace AMP.Extension {
    internal static class CreatureExtension {

        internal static bool IsOtherPlayer(this Creature creature) {
            ItemHolderType itemHolder;
            int networkId;
            SyncFunc.GetCreature(creature, out itemHolder, out networkId);

            if (itemHolder == ItemHolderType.PLAYER && networkId == ModManager.clientInstance.netclient.ClientId) itemHolder = ItemHolderType.NONE;

            return itemHolder == ItemHolderType.PLAYER;
        }

        internal static string[] ReadWardrobe(this Creature creature) {
            List<string> equipment_list = new List<string>();

            if (creature.container != null && creature.container.contents != null) {
                foreach (ItemData item in creature.container.GetAllWardrobe()) {
                    equipment_list.Add(item.id);
                }
            }

            return equipment_list.ToArray();
        }

        internal static void ApplyWardrobe(this Creature creature, string[] equipment_list) {
            bool changed = false;

            if (creature.container == null || creature.container.contents == null) return;

            foreach (string referenceID in equipment_list) {
                bool found = false;
                foreach (ItemData item in creature.container.GetAllWardrobe()) {
                    if (item.id.Equals(referenceID)) {
                        found = true;
                        break;
                    }
                }
                if (!found) {
                    ItemData itemData = Catalog.GetData<ItemData>(referenceID);
                    if (itemData == null) {
                        string replacement = DataReplacementFinder.FindWardrobeReplacement(referenceID);

                        itemData = Catalog.GetData<ItemData>(replacement);
                        if (itemData == null) {
                            Log.Err(Defines.CLIENT, $"Equipment { referenceID } for { creature.creatureId } not found, no replacement found, please check you mods.");
                        } else {
                            Log.Err(Defines.CLIENT, $"Equipment { referenceID } for { creature.creatureId } not found, using { replacement } instead.");
                        }
                    }
                    if (itemData != null && itemData.type == ItemData.Type.Wardrobe) {
                        ItemContent content = new ItemContent(itemData);
                        creature.equipment.EquipWardrobe(content, false);
                        changed = true;
                    }
                }
            }
            if (changed) {
                creature.equipment.UpdateParts();
            }
        }

        internal static Color[] ReadColors(this Creature creature) {
            List<Color> color_list = new List<Color> {
                creature.GetColor(Creature.ColorModifier.Hair),
                creature.GetColor(Creature.ColorModifier.HairSecondary),
                creature.GetColor(Creature.ColorModifier.HairSpecular),
                creature.GetColor(Creature.ColorModifier.EyesIris),
                creature.GetColor(Creature.ColorModifier.EyesSclera),
                creature.GetColor(Creature.ColorModifier.Skin)
            };

            return color_list.ToArray();
        }


        internal static void ApplyColors(this Creature creature, Color[] colors) {
            int i = 0;
            creature.SetColor(colors[i++], Creature.ColorModifier.Hair);
            creature.SetColor(colors[i++], Creature.ColorModifier.HairSecondary);
            creature.SetColor(colors[i++], Creature.ColorModifier.HairSpecular);
            creature.SetColor(colors[i++], Creature.ColorModifier.EyesIris);
            creature.SetColor(colors[i++], Creature.ColorModifier.EyesSclera);
            creature.SetColor(colors[i++], Creature.ColorModifier.Skin, true);
        }

        /// <summary>
        /// Reads the melee attack the creature is currently performing, together with the animation speed the brain plays it with
        /// </summary>
        internal static bool ReadCurrentAttack(this Creature creature, out string attackId, out float speedMultiplier) {
            attackId = "";
            speedMultiplier = 1f;

            if(creature.brain == null || creature.brain.instance == null) return false;
            BrainModuleMelee melee = creature.brain.instance.GetModule<BrainModuleMelee>(false);
            if(melee == null || melee.attack == null || string.IsNullOrEmpty(melee.attack.id)) return false;

            attackId = melee.attack.id;
            speedMultiplier = melee.GetAnimationSpeedMultiplier(melee.attack);
            return true;
        }

        /// <summary>
        /// Plays a melee attack by its id. Attacks belong to the stance (StanceData), they are not part of the AnimationData catalog.
        /// </summary>
        internal static bool PlayAttack(this Creature creature, string stanceId, string attackId, float speedMultiplier, Action onEnd) {
            AttackMotion attack = FindAttackMotion(creature.GetStanceModule()?.currentStanceData, attackId);
            if(attack == null && !string.IsNullOrEmpty(stanceId)) {
                // The current stance is a filtered copy (difficulty, weapons), so also check the stance from the catalog
                StanceData stanceData;
                if(Catalog.TryGetData(stanceId, out stanceData, false)) attack = FindAttackMotion(stanceData, attackId);
            }

            if(attack == null || attack.animationClip == null) {
                Log.Err(Defines.CLIENT, $"Attack {attackId} of stance {stanceId} not found for {creature.creatureId}, please check you mods.");
                return false;
            }

            // Same as the game plays it (BrainModuleMelee.PerformAttack)
            creature.PlayAnimation(attack.animationClip, false, speedMultiplier, onEnd, false, true, false);
            return true;
        }

        private static AttackMotion FindAttackMotion(StanceData stanceData, string attackId) {
            if(stanceData == null) return null;
            return stanceData.AllStanceNodes().OfType<AttackMotion>().FirstOrDefault(motion => motion.id == attackId);
        }

        // Number of parts ReadRagdoll returns, every part except the root
        private static int SyncedPartCount(this Creature creature) {
            int count = creature.ragdoll.parts.Count;
            if(creature.ragdoll.rootPart != null && creature.ragdoll.parts.Contains(creature.ragdoll.rootPart)) count--;
            return count;
        }

        internal static void ReadRagdoll(this Creature creature, out Vector3[] positions, out Quaternion[] rotations, out Vector3[] velocity, out Vector3[] angularVelocity, bool animJawBone = false, bool readMeshBones = false) {
            int count = creature.SyncedPartCount();
            positions       = new Vector3[count];
            rotations       = new Quaternion[count];
            velocity        = new Vector3[count];
            angularVelocity = new Vector3[count];

            creature.ReadRagdollInto(positions, rotations, velocity, angularVelocity, animJawBone, readMeshBones);
        }

        /// <summary>
        /// Reads only the pose into the given arrays, reusing them if they still fit. Used to check if the ragdoll moved, without allocating every tick.
        /// </summary>
        internal static void ReadRagdollPose(this Creature creature, ref Vector3[] positions, ref Quaternion[] rotations, bool animJawBone = false, bool readMeshBones = false) {
            int count = creature.SyncedPartCount();
            if(positions == null || positions.Length != count) positions = new Vector3[count];
            if(rotations == null || rotations.Length != count) rotations = new Quaternion[count];

            creature.ReadRagdollInto(positions, rotations, null, null, animJawBone, readMeshBones);
        }

        private static void ReadRagdollInto(this Creature creature, Vector3[] positions, Quaternion[] rotations, Vector3[] velocity, Vector3[] angularVelocity, bool animJawBone, bool readMeshBones) {
            Vector3 origin = creature.transform.position;
            RagdollPart rootPart = creature.ragdoll.rootPart;
            Ragdoll.Bone jawBone = animJawBone ? creature.ragdoll.GetBone(creature.jaw) : null;

            int i = 0;
            foreach (RagdollPart part in creature.ragdoll.parts) {
                if (part == rootPart) continue;
                if (i >= positions.Length) break;

                // After a slice the original mesh bone stays with the body.
                Transform source = (readMeshBones && !part.isSliced && part.meshBone != null) ? part.meshBone : part.transform;

                Vector3 position;
                Quaternion rotation;
                source.GetPositionAndRotation(out position, out rotation);

                positions[i] = position - origin;

                if (jawBone != null && part.bone == jawBone) {
                    rotations[i] = jawBone.animation.rotation;
                } else {
                    rotations[i] = rotation;
                }

                if (velocity != null)        velocity[i]        = part.physicBody.velocity;
                if (angularVelocity != null) angularVelocity[i] = part.physicBody.angularVelocity;
                i++;
            }
        }

        private static readonly RagdollPart.Type[][] typeGroups = {
            new[] { RagdollPart.Type.LeftHand , RagdollPart.Type.LeftArm  },
            new[] { RagdollPart.Type.RightHand, RagdollPart.Type.RightArm },
            new[] { RagdollPart.Type.LeftFoot , RagdollPart.Type.LeftLeg  },
            new[] { RagdollPart.Type.RightFoot, RagdollPart.Type.RightLeg },
            new[] { RagdollPart.Type.Head     , RagdollPart.Type.Neck     },
        };

        /// <summary>
        /// Returns the types of all grabbed ragdoll parts. If a grabbed part belongs to a type group (like hand and arm),
        /// the whole group gets returned, so the limb is disabled as a whole.
        /// </summary>
        internal static RagdollPart.Type[] GetDisabledParts(this Creature creature) {
            return creature.ragdoll.parts
                           .Where(part => part.isGrabbed)
                           .SelectMany(part => typeGroups.FirstOrDefault(group => group.Contains(part.type)) ?? new[] { part.type })
                           .Distinct()
                           .ToArray();
        }

        /// <param name="skipParts">Parts that are moved by something else (physics driven), they keep their place in the arrays</param>
        internal static void ApplyRagdoll(this Creature creature, Vector3[] positions, Quaternion[] rotations, HashSet<RagdollPart> skipParts = null) {
            int i = positions.Length - 1;
            List<RagdollPart> parts = creature.ragdoll.parts;
            RagdollPart rootPart = creature.ragdoll.rootPart;
            
            for (int j = parts.Count - 1; j >= 0; j--) { 
                RagdollPart part = parts[j];

                if(part == rootPart) continue;
                if(skipParts != null && skipParts.Contains(part)) { i--; continue; }
                //foreach(Ragdoll.Bone bone in creature.ragdoll.bones) {
                if(positions.Length <= i) continue; // Prevent errors when the supplied vectors dont match the creatures
                if(rotations.Length <= i) continue; // Prevent errors when the supplied rotations dont match the creatures
                if(i < 0) continue;

                //part.meshBone.position       = positions[i];
                //part.bone.mesh.position      = positions[i];
                //part.bone.animation.position = positions[i];

                //part.meshBone.rotation  = rotations[i];
                //part.bone.mesh.rotation = rotations[i];
                //part.bone.animation.rotation = rotations[i];

                // Both in one engine call, this runs for every part of every synced ragdoll each frame
                part.transform.SetPositionAndRotation(positions[i], rotations[i]);

                i--;
            }
            // No Ragdoll.SavePartsPosition() needed, the game saves them itself right before it loads them
        }

        /// <param name="new_vectors">Buffer for the smoothed positions, reused as long as the size matches</param>
        /// <param name="new_rots">Buffer for the smoothed rotations, reused as long as the size matches</param>
        internal static void SmoothDampRagdoll(this Creature creature, Vector3[] positions, Quaternion[] rotations, ref Vector3[] positionVelocity, ref Quaternion[] rotationVelocity, ref Vector3[] new_vectors, ref Quaternion[] new_rots, float smoothTime = -1f, RagdollPart.Type[] disabled_parts = null, HashSet<RagdollPart> skipParts = null) {
            if(smoothTime < 0) smoothTime = Config.MOVEMENT_DELTA_TIME;

            // ApplyRagdoll goes by the array length, so the buffers have to match exactly
            if(new_vectors == null || new_vectors.Length != positions.Length) new_vectors = new Vector3[positions.Length];
            if(new_rots    == null || new_rots.Length    != rotations.Length) new_rots    = new Quaternion[rotations.Length];

            // The same for all parts, so only ask the engine once instead of several times per part
            Vector3 origin = creature.transform.position;
            float deltaTime = Time.deltaTime;

            RagdollPart rootPart = creature.ragdoll.rootPart;

            int i = 0;
            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == rootPart) continue;
                if(positions.Length <= i) continue; // Prevent errors when the supplied vectors dont match the creatures
                /*if(disabled_parts.Contains(part.type)) { // Skip parts that are disabled
                    i++;
                    continue;
                }*/

                Vector3 currentPosition;
                Quaternion currentRotation;
                part.transform.GetPositionAndRotation(out currentPosition, out currentRotation);

                new_vectors[i] = Vector3.SmoothDamp(currentPosition, positions[i] + origin, ref positionVelocity[i], smoothTime, Mathf.Infinity, deltaTime);
                new_rots   [i] = QuaternionExtension.SmoothDamp(currentRotation, rotations[i], ref rotationVelocity[i], smoothTime, deltaTime);
                i++;
            }
            creature.ApplyRagdoll(new_vectors, new_rots, skipParts);
        }

        private static BrainModuleStance GetStanceModule(this Creature creature) {
            if(creature.brain == null || creature.brain.instance == null) return null;
            return creature.brain.instance.GetModule<BrainModuleStance>(false);
        }

        /// <summary>
        /// Reads the current stance (combat stance like shield, dual wield, ...) and the idle pose within it
        /// </summary>
        internal static void ReadStance(this Creature creature, out string stanceId, out string idlePoseId) {
            BrainModuleStance module = creature.GetStanceModule();
            stanceId   = module?.currentStanceData?.id ?? "";
            idlePoseId = module?.currentPose?.id ?? "";
        }

        /// <summary>
        /// Applies a synced stance and idle pose. The brain isn't running on creatures we don't own, so the pose is applied instantly,
        /// the stance module only blends between poses (and picks random new ones) in its Update.
        /// </summary>
        /// <summary>
        /// Runs the stance module, even though the brain is stopped (creatures we don't own).
        /// SetStance only sets the goal, the animator only takes it while it is in the idle stance, the module keeps setting it in its Update
        /// until it did, and blends the upper body into the pose. Without it the creature stays in the default idle.
        /// It doesn't pick random poses, so it doesn't fight the synced one.
        /// </summary>
        internal static void UpdateStance(this Creature creature) {
            if(!creature.initialized || creature.animator == null) return;
            if(creature.brain != null && creature.brain.instance != null && creature.brain.instance.isActive) return; // The brain does it itself

            creature.GetStanceModule()?.Update();
        }

        internal static void ApplyStance(this Creature creature, string stanceId, string idlePoseId) {
            BrainModuleStance module = creature.GetStanceModule();
            if(module == null) return;

            if(!string.IsNullOrEmpty(stanceId) && (module.currentStanceData == null || module.currentStanceData.id != stanceId)) {
                module.SetStance(stanceId);
            }
            if(!string.IsNullOrEmpty(idlePoseId) && (module.currentPose == null || module.currentPose.id != idlePoseId)) {
                module.ChangeIdlePose(idlePoseId, instant: true, ignoreDelay: true);
            }
        }

        /// <summary>
        /// Moves the ragdoll parts towards the synced pose by setting their velocity, so they stay physical (react to hits, push and get pushed)
        /// and get pulled back into the pose afterwards. Needs to be called from FixedUpdate.
        /// </summary>
        /// <param name="positions">Part positions relative to the creature root, same order as ReadRagdoll</param>
        /// <param name="rootVelocity">Velocity the creature root is moving with, so the parts move along with it. Only added to parts that aren't children of the creature, those already get carried along when it moves</param>
        /// <returns>Average distance in meters between the parts and the pose, before moving them</returns>
        internal static float DriveRagdoll(this Creature creature, Vector3[] positions, Quaternion[] rotations, Vector3 rootVelocity) {
            float responsiveness = Config.RAGDOLL_PHYSICS_RESPONSIVENESS;
            float snapDistanceSqr = Config.RAGDOLL_PHYSICS_SNAP_DISTANCE * Config.RAGDOLL_PHYSICS_SNAP_DISTANCE;
            Vector3 origin = creature.transform.position;

            float totalError = 0f;
            int i = 0;
            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == creature.ragdoll.rootPart) continue; // Not part of the synced pose, follows through its joints
                if(i >= positions.Length || i >= rotations.Length) break; // Prevent errors when the supplied vectors dont match the creatures

                Vector3 partRootVelocity = part.transform.IsChildOf(creature.transform) ? Vector3.zero : rootVelocity;
                totalError += DrivePart(part, origin + positions[i], rotations[i], partRootVelocity, responsiveness, Config.RAGDOLL_PHYSICS_MAX_SPEED, snapDistanceSqr);
                i++;
            }

            return i > 0 ? totalError / i : 0f;
        }

        /// <summary>
        /// Moves a single part towards the target by setting its velocity, see DriveRagdoll. Needs to be called from FixedUpdate.
        /// </summary>
        /// <returns>Distance in meters between the part and the target, before moving it</returns>
        internal static float DrivePart(RagdollPart part, Vector3 targetPos, Quaternion targetRot, Vector3 rootVelocity, float responsiveness, float maxSpeed, float snapDistanceSqr) {
            PhysicBody body = part.physicBody;
            Vector3 offset = targetPos - part.transform.position;

            if(offset.sqrMagnitude > snapDistanceSqr) {
                // Too far off, pulling it over would just stretch the ragdoll
                part.transform.SetPositionAndRotation(targetPos, targetRot);
                body.velocity = rootVelocity;
                body.angularVelocity = Vector3.zero;
                return offset.magnitude;
            }

            body.velocity = Vector3.ClampMagnitude(rootVelocity + offset * responsiveness, maxSpeed);

            Quaternion delta = targetRot * Quaternion.Inverse(part.transform.rotation);
            float angle;
            Vector3 axis;
            delta.ToAngleAxis(out angle, out axis);
            if(angle > 180f) angle -= 360f;
            if(Mathf.Abs(angle) > 0.1f && !float.IsInfinity(axis.x) && !float.IsNaN(axis.x)) {
                body.angularVelocity = axis * (angle * Mathf.Deg2Rad * responsiveness);
            } else {
                body.angularVelocity = Vector3.zero;
            }
            return offset.magnitude;
        }

        /// <summary>
        /// Places the ragdoll parts between a captured pose (from ReadRagdoll) and the current animation pose.
        /// Used to blend over from the synced ragdoll to the creatures own animation, instead of snapping to it.
        /// </summary>
        /// <param name="t">0 = captured pose, 1 = animation</param>
        internal static void BlendRagdollToAnimation(this Creature creature, Vector3[] fromPositions, Quaternion[] fromRotations, float t) {
            t = Mathf.SmoothStep(0f, 1f, t);
            Vector3 origin = creature.transform.position;

            int i = 0;
            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == creature.ragdoll.rootPart) continue;
                if(i >= fromPositions.Length || i >= fromRotations.Length) break;

                Transform animation = part.bone != null ? part.bone.animation : null;
                if(animation != null) {
                    // The captured positions are relative to the root, so the pose moves along with the creature instead of being left behind
                    Vector3 from = origin + fromPositions[i];
                    part.transform.SetPositionAndRotation(Vector3.Lerp(from, animation.position, t), Quaternion.Slerp(fromRotations[i], animation.rotation, t));
                }
                i++;
            }
        }

        /// <summary>
        /// Makes sure no part can come off. sliceAllowed alone isn't enough, a joint that breaks (ripping, enabled by grabbing, telekinesis or slow motion)
        /// slices the part without checking it (RagdollPart.OnJointBreak).
        /// </summary>
        internal static void PreventDismemberment(this Creature creature) {
            if(creature == null || creature.ragdoll == null) return;

            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == null) continue;
                part.sliceAllowed = false;
                part.ripBreak = false; // EnableCharJointBreakForce doesn't do anything without it
                if(part.characterJoint != null) {
                    part.characterJoint.breakForce = Mathf.Infinity;
                    part.characterJoint.breakTorque = Mathf.Infinity;
                }
            }
        }

        internal static bool IsRagdolled(this Creature creature) {
            return (ModManager.safeFile.modSettings.useAdvancedNpcSyncing && creature.ragdoll.state != Ragdoll.State.NoPhysic)
                || creature.isKilled
                || (creature.spawnTime + 2 > Time.time && creature.ragdoll != null && creature.ragdoll.state == Ragdoll.State.Inert)
                ;
        }

        /// <summary>
        /// Turns the collision between the colliders of the creature itself off, or back to how the game sets it up.
        /// Allowing it must not enable every pair: the game ignores the collision between neighbouring parts (RagdollPart.ignoredParts),
        /// their colliders overlap at the joints. Enabling those makes every joint push itself apart in every physics step.
        /// </summary>
        internal static void SetSelfCollision(this Creature creature, bool allowCollision) {
            Collider[] colliders = creature.GetComponentsInChildren<Collider>(includeInactive: true);
            for(int i = 0; i < colliders.Length; i++) {
                for(int j = i + 1; j < colliders.Length; j++) {
                    if(colliders[i] == colliders[j])
                        continue;
                    Physics.IgnoreCollision(colliders[i], colliders[j], ignore: !allowCollision);
                }
            }

            if(allowCollision) creature.IgnoreNeighbourPartCollision();
        }

        // Same as RagdollPart.Init does it
        private static void IgnoreNeighbourPartCollision(this Creature creature) {
            if(creature.ragdoll == null) return;

            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == null || part.ignoredParts == null || part.ignoredParts.Count == 0) continue;

                Collider[] partColliders = part.GetComponentsInChildren<Collider>(true);
                foreach(RagdollPart ignoredPart in part.ignoredParts) {
                    if(ignoredPart == null) continue;

                    Collider[] ignoredColliders = ignoredPart.GetComponentsInChildren<Collider>(true);
                    foreach(Collider collider in partColliders) {
                        foreach(Collider ignoredCollider in ignoredColliders) {
                            Physics.IgnoreCollision(collider, ignoredCollider, true);
                        }
                    }
                }
            }
        }
    }
}
