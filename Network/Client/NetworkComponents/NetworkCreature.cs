using AMP.Data;
using AMP.Datatypes;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents.Parts;
using AMP.Network.Data.Sync;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using AMP.Threading;
using System;
using System.Collections.Generic;
using ThunderRoad;
using ThunderRoad.Skill.SpellPower;
using UnityEngine;

namespace AMP.Network.Client.NetworkComponents {
    internal class NetworkCreature : NetworkPosition {

        internal Creature creature;
        internal CreatureNetworkData creatureNetworkData;

        internal Vector3[] ragdollPositions = null;
        internal Vector3[] ragdollPartsVelocity = null;
        internal Quaternion[] rotationVelocity = null;
        internal Quaternion[] ragdollRotations = null;

        internal RagdollPart.Type[] disabled_parts = new RagdollPart.Type[0];
        
        internal bool slowmo = false;
        private (int id, int generation)? remoteAttackTarget;
        private Transform combatLookTarget;
        private float reportedLightningStunExpiry;

        internal void Init(CreatureNetworkData creatureNetworkData) {
            if(this.creatureNetworkData != creatureNetworkData) {
                registeredEvents = false;
                reportedLightningStunExpiry = 0f;
            }
            this.creatureNetworkData = creatureNetworkData;

            targetPos = this.creatureNetworkData.position;
            //Log.Warn("INIT Creature");

            if(ModManager.clientSync.syncData.owningCreatures.Contains(creatureNetworkData.networkedId) != IsSending()) {
                creatureNetworkData.SetOwnership(ModManager.clientSync.syncData.owningCreatures.Contains(creatureNetworkData.networkedId));
            }

            if(!IsSending()) UpdateCreature();
            RegisterEvents();

            if(Config.SHOW_CREATURE_DEBUG_INDICATOR) gameObject.GetElseAddComponent<CreatureDebugIndicator>();
        }

        internal override bool IsSending() {
            return creatureNetworkData != null && creatureNetworkData.clientsideId > 0;
        }

        void Awake () {
            OnAwake();
        }

        protected void OnAwake() {
            creature = GetComponent<Creature>();

            SetSelfCollision(false);

            //creature.locomotion.rb.drag = 0;
            //creature.locomotion.rb.angularDrag = 0;

            NetworkComponentManager.SetTickRate(this, (int) (0.2f / Time.fixedDeltaTime), ManagedLoops.FixedUpdate);
        }

        public override ManagedLoops EnabledManagedLoops => ManagedLoops.FixedUpdate | ManagedLoops.Update;

        public override void ManagedFixedUpdate() {
            if(IsSending()) {
                CheckForMagic();
            } else {
                LightningStunSync.Report(creatureNetworkData, ref reportedLightningStunExpiry);
                DriveRagdollPhysics();
            }
        }
        
        public override void ManagedUpdate() {
            if(IsSending()) return;
            
            // Before the checks below, the animation should keep up even if no packets came in for a while (standing still)
            if(!(this is NetworkPlayerCreature)) {
                creature.UpdateStance();
                UpdateCombatLook();
            }

            //Log.Debug(creature.lastInteractionTime + " / " + Time.time);
            if(creature.lastInteractionTime < Time.time - (Config.NET_COMP_DISABLE_DELAY / 1000f)) return;
            if(!creature.initialized) return;
            if(creatureNetworkData != null && creatureNetworkData.isSpawning) return;

            //if(creatureNetworkData != null) Log.Info("NetworkCreature");

            base.ManagedUpdate();

            // Toggle got changed, the creature moved in / out of the physics range, or the driving failed. Set the creature up for the other mode.
            // Before the visibility check, the physics driving keeps running for creatures that aren't visible
            UpdatePhysicsRange();
            if(ragdollPositions != null && physicsDriving != WantsPhysicsDriving) UpdateCreature();

            try {
                if(!creature.IsVisible()) {
                    if(Config.LOG_RAGDOLL_DEBUGGING) RagdollDebug("update" + GetInstanceID(), $"{creature.name}: skipped, not visible"); // RAGDOLL-DEBUG
                    return;
                }
            }catch(Exception) { }

            if(physicsDriving) {
                // The parts get moved in the physics step
            } else if(ragdollPositions != null && ragdollRotations != null) {
                //creature.ApplyRagdoll(ragdollPositions, ragdollRotations);
                creature.SmoothDampRagdoll(ragdollPositions, ragdollRotations, ref ragdollPartsVelocity, ref rotationVelocity, ref smoothPositions, ref smoothRotations, SMOOTHING_TIME, disabled_parts, physicsParts);
                if(Config.LOG_RAGDOLL_DEBUGGING) RagdollDebug("update" + GetInstanceID(), $"{creature.name}: applied ragdoll, {ragdollPositions.Length} synced parts, {creature.ragdoll.parts.Count} creature parts, state {creature.ragdoll.state}"); // RAGDOLL-DEBUG
            /* Not needed anymore since the stance is synced properly, kept in case the switch needs smoothing again
            } else if(blendStartTime >= 0) {
                // Just switched from the synced ragdoll back to the animation, blend over to it
                float t = Defines.RAGDOLL_TO_ANIMATION_BLEND_TIME > 0 ? (Time.time - blendStartTime) / Defines.RAGDOLL_TO_ANIMATION_BLEND_TIME : 1f;
                if(t >= 1f || creature.isKilled) {
                    blendStartTime = -1;
                    blendFromPositions = null;
                    blendFromRotations = null;
                } else {
                    creature.BlendRagdollToAnimation(blendFromPositions, blendFromRotations, t);
                }
            */
            } else {
                if(Config.LOG_RAGDOLL_DEBUGGING) RagdollDebug("update" + GetInstanceID(), $"{creature.name}: no ragdoll data"); // RAGDOLL-DEBUG
            }
            
            creature.locomotion.physicBody.velocity = positionVelocity;
            creature.locomotion.velocity = positionVelocity;
        }
        
        internal bool PlayRemoteAttack(CreatureAnimationPacket attack) {
            if(creature == null || !creature.initialized || creature.isKilled) return false;
            if(!creature.PlayAttack(attack.stanceId, attack.attackId, attack.speedMultiplier, ClearAttackTarget)) return false;
            remoteAttackTarget = (attack.targetId, attack.avatarGeneration);
            if(ragdollPositions == null) {
                // The wind-up can arrive ahead of the unreliable turn update.
                creature.transform.eulerAngles = new Vector3(0f, attack.rotationY, 0f);
                UpdateCombatLook();
            }
            return true;
        }

        private void ClearAttackTarget() {
            remoteAttackTarget = null;
        }

        private void UpdateCombatLook() {
            var sync = ModManager.clientSync;
            if(sync == null || creatureNetworkData == null || !creature.initialized) return;
            Transform eyes = null;
            if(!creature.isKilled && !creature.ragdoll.standingUp && ragdollPositions == null) {
                var target = CreatureTargetPacket.Resolve(sync.syncData, remoteAttackTarget ?? creatureNetworkData.combatTarget);
                if(target != null && target != creature) eyes = target.centerEyes;
            }
            if(ReferenceEquals(combatLookTarget, eyes)) return;

            var look = creature.brain?.instance?.GetModule<BrainModuleLookAt>(false);
            if(look == null) return;
            if(eyes != null) {
                look.SetLookAt(eyes, bodyBehaviour: BrainModuleLookAt.BodyBehaviour.None);
            } else {
                look.StopLookAt();
            }
            combatLookTarget = eyes;
        }

        // Parts that get driven with physics in FixedUpdate instead of being placed (arms of other players), null if there are none
        protected HashSet<RagdollPart> physicsParts = null;

        // Reused every frame by SmoothDampRagdoll, so it doesn't allocate new arrays
        private Vector3[] smoothPositions;
        private Quaternion[] smoothRotations;

        // RAGDOLL-DEBUG: Temporary diagnostics, logs each key at most once per second. Thread safe, packets call it from the network thread.
        // Check Config.LOG_RAGDOLL_DEBUGGING before calling it, otherwise the message gets built for nothing
        private static readonly Dictionary<string, DateTime> ragdollDebugTimes = new Dictionary<string, DateTime>();
        internal static void RagdollDebug(string key, string message) {
            if(!Config.LOG_RAGDOLL_DEBUGGING) return;
            
            lock(ragdollDebugTimes) {
                DateTime last;
                if(ragdollDebugTimes.TryGetValue(key, out last) && (DateTime.UtcNow - last).TotalSeconds < 1) return;
                ragdollDebugTimes[key] = DateTime.UtcNow;
            }
            Log.Warn("RAGDOLL-DEBUG", message);
        }

        private void UpdateLocomotionAnimation() {
            if(creature.currentLocomotion.isGrounded && creature.currentLocomotion.horizontalSpeed + Mathf.Abs(creature.currentLocomotion.angularSpeed) > creature.stationaryVelocityThreshold) {
                Vector3 vector = creature.transform.InverseTransformDirection(creature.currentLocomotion.velocity);
                creature.animator.SetFloat(Creature.hashStrafe, vector.x * (1f / creature.transform.lossyScale.x), creature.animationDampTime, Time.fixedDeltaTime);
                creature.animator.SetFloat(Creature.hashTurn, creature.currentLocomotion.angularSpeed * (1f / creature.transform.lossyScale.y) * creature.turnAnimSpeed, creature.animationDampTime, Time.fixedDeltaTime);
                creature.animator.SetFloat(Creature.hashSpeed, vector.z * (1f / creature.transform.lossyScale.z), creature.animationDampTime, Time.fixedDeltaTime);
            } else {
                creature.animator.SetFloat(Creature.hashStrafe, 0f, creature.animationDampTime, Time.fixedDeltaTime);
                creature.animator.SetFloat(Creature.hashTurn, 0f, creature.animationDampTime, Time.fixedDeltaTime);
                creature.animator.SetFloat(Creature.hashSpeed, 0f, creature.animationDampTime, Time.fixedDeltaTime);
            }
        }
        
        public void SetRagdollInfo(Vector3[] positions, Quaternion[] rotations) {
            this.ragdollPositions = positions;
            this.ragdollRotations = rotations;
            
            if(positions != null) {
                if(ragdollPartsVelocity == null || ragdollPartsVelocity.Length != positions.Length) { // We only want to set the velocity if ragdoll parts are synced
                    ragdollPartsVelocity = new Vector3[positions.Length];
                    rotationVelocity = new Quaternion[positions.Length];
                    physicsDrivingFailed = false; // Ragdoll syncing (re)starts, give the physics driving another try
                    UpdateCreature(true);
                }
            } else if(ragdollPartsVelocity != null) {
                // Remember what is shown right now, so we can blend over to the animation instead of snapping to it
                // Not needed anymore since the stance is synced properly, see ManagedUpdate
                //if(creature != null && !creature.isKilled && !(this is NetworkPlayerCreature)) {
                //    Vector3[] velocities, angularVelocities;
                //    creature.ReadRagdoll(out blendFromPositions, out blendFromRotations, out velocities, out angularVelocities);
                //    blendStartTime = Time.time;
                //}

                ragdollPartsVelocity = null;
                rotationVelocity = null;
                UpdateCreature();
            }
        }
        
        #region Register Events
        private bool registeredEvents = false;
        internal void RegisterEvents() {
            if(registeredEvents) return;
            if(creature == null) return;
            
            creature.OnDamageEvent += Creature_OnDamageEvent;
            creature.OnHealEvent += Creature_OnHealEvent;
            creature.OnKillEvent += Creature_OnKillEvent;
            creature.OnDespawnEvent += Creature_OnDespawnEvent;
            creature.OnHeightChanged += Creature_OnHeightChanged;
            
            creature.ragdoll.OnSliceEvent += Ragdoll_OnSliceEvent;
            creature.ragdoll.OnTelekinesisGrabEvent += Ragdoll_OnTelekinesisGrabEvent;
            creature.ragdoll.OnTelekinesisReleaseEvent += Ragdoll_OnTelekinesisReleaseEvent;
            creature.ragdoll.OnGrabEvent += Ragdoll_OnGrabEvent;
            creature.ragdoll.OnUngrabEvent += Ragdoll_OnUngrabEvent;
            
            RegisterGrabEvents();
            RegisterBrainEvents();
            
            if(!IsSending()) {
                ClientSync.EquipItemsForCreature(creatureNetworkData.networkedId, ItemHolderType.CREATURE);
            }
            
            registeredEvents = true;
        }
        
        private void Creature_OnHeightChanged() {
            if(creature.GetHeight() != creatureNetworkData.height) {
                new SizeChangePacket(creatureNetworkData);
            }
        }
        
        protected void RegisterGrabEvents() {
            if(creature.handLeft != null && creature.handRight != null) {
                foreach(RagdollHand rh in new RagdollHand[] { creature.handLeft, creature.handRight }) {
                    rh.OnGrabEvent += RagdollHand_OnGrabEvent;
                    rh.OnUnGrabEvent += RagdollHand_OnUnGrabEvent;
                    
                    if(rh.grabbedHandle != null && IsSending()) RagdollHand_OnGrabEvent(rh.side, rh.grabbedHandle, 0, null, EventTime.OnEnd);
                }
            }
            if(creature.holders != null) {
                foreach(Holder holder in creature.holders) {
                    holder.UnSnapped += Holder_UnSnapped;
                    holder.Snapped += Holder_Snapped;
                    
                    if(holder.items.Count > 0 && IsSending()) Holder_Snapped(holder.items[0]);
                }
            }
        }
        
        protected void RegisterBrainEvents() {
            if(creature.brain == null) return;
            
        }
        #endregion
        
        #region Unregister Events
        public override void ManagedOnDisable() {
            Destroy(this);
            UnregisterEvents();
        }
        
        internal void UnregisterEvents() {
            if(creature != null) creature.OnDespawnEvent -= Creature_OnDespawnEvent;
            if(!registeredEvents) return;
            
            creature.OnDamageEvent -= Creature_OnDamageEvent;
            creature.OnHealEvent -= Creature_OnHealEvent;
            creature.OnKillEvent -= Creature_OnKillEvent;
            creature.OnHeightChanged -= Creature_OnHeightChanged;
            
            creature.ragdoll.OnSliceEvent -= Ragdoll_OnSliceEvent;
            creature.ragdoll.OnTelekinesisGrabEvent -= Ragdoll_OnTelekinesisGrabEvent;
            creature.ragdoll.OnTelekinesisReleaseEvent -= Ragdoll_OnTelekinesisReleaseEvent;
            creature.ragdoll.OnGrabEvent -= Ragdoll_OnGrabEvent;
            creature.ragdoll.OnUngrabEvent -= Ragdoll_OnUngrabEvent;
            
            UnregisterGrabEvents();
            UnregisterBrainEvents();
            
            registeredEvents = false;
        }
        
        protected void UnregisterGrabEvents() {
            if(creature.handLeft != null && creature.handRight != null) {
                foreach(RagdollHand rh in new RagdollHand[] { creature.handLeft, creature.handRight }) {
                    rh.OnGrabEvent -= RagdollHand_OnGrabEvent;
                    rh.OnUnGrabEvent -= RagdollHand_OnUnGrabEvent;
                }
            }
            foreach(Holder holder in creature.holders) {
                holder.UnSnapped -= Holder_UnSnapped;
                holder.Snapped -= Holder_Snapped;
            }
        }
        
        protected void UnregisterBrainEvents() {
            if(creature.brain == null) return;
            
        }
        #endregion
        
        #region Ragdoll Events
        // Parts sliced because of a CreatureSlicePacket, their slice event shouldn't be sent back
        private readonly HashSet<RagdollPart> remoteSlicedParts = new HashSet<RagdollPart>();
        internal void MarkRemoteSlice(RagdollPart part) {
            if(part != null) remoteSlicedParts.Add(part);
        }

        private void Ragdoll_OnSliceEvent(RagdollPart ragdollPart, EventTime eventTime) {
            if(eventTime == EventTime.OnStart) return;

            if(remoteSlicedParts.Remove(ragdollPart)) return;
            if(creatureNetworkData == null || creatureNetworkData.networkedId <= 0) return;

            // Also sent when we don't own the creature, otherwise the owner keeps the part attached and its pose pulls it back to the body.
            // Sending it twice (both sliced it) doesn't matter, TrySlice ignores parts that are already sliced.
            Log.Debug(Defines.CLIENT, $"Event: Creature {creatureNetworkData.creatureType} ({creatureNetworkData.networkedId}) lost {ragdollPart.type}.");
            
            new CreatureSlicePacket(creatureNetworkData.networkedId, ragdollPart).SendToServerReliable();
        }
        
        private void Ragdoll_OnTelekinesisGrabEvent(SpellTelekinesis spellTelekinesis, HandleRagdoll handleRagdoll) {
            if(!IsSending()) {
                creatureNetworkData.RequestOwnership(true);
            }
        }
        
        private void Ragdoll_OnTelekinesisReleaseEvent(SpellTelekinesis spellTelekinesis, HandleRagdoll handleRagdoll, bool lastHandler) {
            if(!lastHandler) return;
            
            creatureNetworkData.ConvertToSoftOwnership();
        }
        
        private void Ragdoll_OnGrabEvent(RagdollHand ragdollHand, HandleRagdoll handleRagdoll) {
            if(!ragdollHand.creature.isPlayer) return;
            if(!IsSending()) {
                creatureNetworkData.RequestOwnership(true);
            }
        }
        
        private void Ragdoll_OnUngrabEvent(RagdollHand ragdollHand, HandleRagdoll handleRagdoll, bool lastHandler) {
            if(!lastHandler) return;
            
            creatureNetworkData.ConvertToSoftOwnership();
        }
        #endregion
        
        #region Creature Events
        private void Creature_OnDespawnEvent(EventTime eventTime) {
            if(eventTime == EventTime.OnEnd) return;
            int creatureId = creatureNetworkData.networkedId;
            if(creatureId <= 0 || creatureNetworkData.creature != creature) return;

            creatureNetworkData.DetachReplica();
            Destroy(this);

            // Keep the record until the server confirms the despawn.
            var sync = ModManager.clientSync;
            if(!IsSending() || sync == null ||
                !sync.syncData.creatures.TryGetValue(creatureId, out var tracked) || tracked != creatureNetworkData) return;

            creatureNetworkData.awaitingDespawn = true;
            Log.Debug(Defines.CLIENT, $"Event: Creature {creatureNetworkData.creatureType} ({creatureId}) is despawned.");
            new CreatureDepawnPacket(creatureId).SendToServerReliable();
        }
        
        private void Creature_OnKillEvent(CollisionInstance collisionInstance, EventTime eventTime) {
            if(eventTime == EventTime.OnEnd) UpdateCreature();
            if(eventTime == EventTime.OnStart) return;
            if(creatureNetworkData.networkedId <= 0) return;
            
            /*if(creatureNetworkData.health > 0 && IsSending()) {
                if(!collisionInstance.IsDoneByPlayer()) {
                    creature.currentHealth = creatureNetworkData.health;
                    throw new Exception("Creature died by unknown causes, need to throw this exception to prevent it.");
                }
            }*/
            // Same as with the damage: Only take it over and tell the others, if we killed it. Otherwise the client that did will report it
            if(creatureNetworkData.health > 0 && (IsSending() || collisionInstance.IsDoneByLocalAuthority()) && !collisionInstance.IsDoneByRemotePlayerSpell()) {
                creatureNetworkData.health = -1;

                creatureNetworkData.RequestOwnership();
                new CreatureHealthSetPacket(creatureNetworkData).SendToServerReliable();
            }
            
            if(creature.isKilled) return;
            if(!hasPhysicsModifiers) hasPhysicsModifiers = true;
            UpdateCreature();
        }
        
        private void Creature_OnHealEvent(float heal, Creature healer, EventTime eventTime) {
            if(creatureNetworkData.networkedId <= 0) return;
            if(healer == null) return;
            
            new CreatureHealthChangePacket(creatureNetworkData.networkedId, heal).SendToServerReliable();
            Log.Debug(Defines.CLIENT, $"Healed {creatureNetworkData.creatureType} ({creatureNetworkData.networkedId}) with {heal} heal.");
        }
        
        private void Creature_OnDamageEvent(CollisionInstance collisionInstance, EventTime eventTime) {
            // Spell of another player we only run for the visuals, its caster reports the hit
            if(collisionInstance.IsDoneByRemotePlayerSpell()) {
                creature.currentHealth = creatureNetworkData.health;
                return;
            }

            // On a creature we don't own, only the damage of our own player and the creatures we own counts. Everything else (like the weapon of an other player,
            // which is synced and hits our copy as well) gets reported by whoever caused it, otherwise it counts twice and the ownership gets transfered to us
            if (!IsSending() && !collisionInstance.IsDoneByLocalAuthority()) {
                creature.currentHealth = creatureNetworkData.health;
                return;
            }
            if(collisionInstance.IsDoneByCreature(creatureNetworkData.creature)) return; // If the damage is done by the creature itself, ignore it
            if(creatureNetworkData.networkedId <= 0) return;
            
            float damage = creatureNetworkData.creature.currentHealth - creatureNetworkData.health; // Should be negative
            if(damage >= 0) return; // No need to send it, if there was no damaging
            //Log.Debug(collisionInstance.damageStruct.damage + " / " + damage);
            creatureNetworkData.health = creatureNetworkData.creature.currentHealth;
            
            //creatureNetworkData.RequestOwnership();
            new CreatureHealthChangePacket(creatureNetworkData.networkedId, damage).SendToServerReliable();
            Log.Debug(Defines.CLIENT, $"Damaged {creatureNetworkData.creatureType} ({creatureNetworkData.networkedId}) with {damage} damage.");
        }
        #endregion
        
        #region Holder Events
        private void Holder_Snapped(Item item) {
            if(!IsSending()) return;
            
            NetworkItem networkItem = item.GetComponent<NetworkItem>();
            if(networkItem == null) return;
            
            Dispatcher.Enqueue(() => {
                networkItem.OnHoldStateChanged();
                
                Log.Debug(Defines.CLIENT, $"Event: Snapped item {networkItem.itemNetworkData.dataId} to {networkItem.itemNetworkData.holdingStatesInfo}.");
            });
        }
        
        private void Holder_UnSnapped(Item item) {
            if(!IsSending()) return;
            
            NetworkItem networkItem = item.GetComponent<NetworkItem>();
            if(networkItem == null) return;
            
            Dispatcher.Enqueue(() => {
                networkItem.OnHoldStateChanged();
                
                Log.Debug(Defines.CLIENT, $"Event: Unsnapped item {networkItem.itemNetworkData.dataId}.");
            });
        }
        #endregion
        
        #region RagdollHand Events
        private void RagdollHand_OnGrabEvent(Side side, Handle handle, float axisPosition, HandlePose orientation, EventTime eventTime) {
            if(eventTime != EventTime.OnEnd) return; // Needs to be at end so everything is applied
            if(!IsSending()) return;

            NetworkItem networkItem = handle?.item?.GetComponentInParent<NetworkItem>();
            if(networkItem != null) {
                networkItem.OnHoldStateChanged();

                Log.Debug(Defines.CLIENT, $"Event: Grabbed item {networkItem.itemNetworkData.dataId} by {networkItem.itemNetworkData.holdingStatesInfo}.");
            } else {
                NetworkCreature networkCreature = handle?.GetComponentInParent<NetworkCreature>();
                if(networkCreature != null && !networkCreature.IsSending() && creatureNetworkData != null) { // Check if creature found and creature calling the event is player
                    Log.Debug(Defines.CLIENT, $"Event: Grabbed creature {networkCreature.creatureNetworkData.creatureType} by player with hand {side}.");
                    
                    creatureNetworkData.RequestOwnership(true);
                }
            }
        }

        private void RagdollHand_OnUnGrabEvent(Side side, Handle handle, bool throwing, EventTime eventTime) {
            if(eventTime != EventTime.OnEnd) return; // Needs to be at end so everything is applied
            if(!IsSending()) return;
            if(handle == null) return;

            NetworkItem networkItem = handle.item?.GetComponentInParent<NetworkItem>();
            try {
                if (networkItem != null) {
                    networkItem.OnHoldStateChanged();

                    Log.Debug(Defines.CLIENT, $"Event: Ungrabbed item {networkItem.itemNetworkData.dataId}.");
                } else {
                    creatureNetworkData.ConvertToSoftOwnership();
                }
            } catch (NullReferenceException) { } // Null check seems to cause it when no network item component is found
        }
        #endregion

        #region Brain Events

        #endregion

        #region Creature Fixes
        protected bool hasPhysicsModifiers = false;
        internal virtual void UpdateCreature(bool reset_pos = false) {
            if(creature == null) return;

            bool owning = IsSending();

            if(owning) {
                NetworkComponentManager.SetTickRate(this, UnityEngine.Random.Range(50, 200), ManagedLoops.Update);
                NetworkComponentManager.SetTickRate(this, (int) (0.2f / Time.fixedDeltaTime), ManagedLoops.FixedUpdate);
            } else {
                NetworkComponentManager.SetTickRate(this, 1, ManagedLoops.Update);
                NetworkComponentManager.SetTickRate(this, 1, ManagedLoops.FixedUpdate); // The ragdoll might get driven every physics step
            }

            bool enablePhysics = owning || (ragdollPositions == null || ragdollPositions.Length == 0);
            bool enableBrain = owning;
            bool enableSelfDamage = owning;
            bool shouldBeKilled = creatureNetworkData != null && (creatureNetworkData.health <= 0 || creature.currentHealth <= 0) && !creature.isKilled;

            if(shouldBeKilled) {
                enablePhysics = true;
                enableBrain = false;
                enableSelfDamage = false;

                creature.Kill();
                Log.Warn("Killed " + creature.gameObject.name);
            } else if(creature.isKilled) {
                enableBrain = false;
                enableSelfDamage = false;
            }

            combatLookTarget = null;
            if(enableBrain) {
                ClearAttackTarget();
                creature.brain?.instance?.Start();
            } else {
                creature.brain?.instance?.Stop();
            }

            creature.ragdoll.allowSelfDamage = enableSelfDamage;
            SetSelfCollision(enableSelfDamage);

            if(enablePhysics) {
                if(!creature.isKilled) {
                    if(creature.ragdoll.state == Ragdoll.State.Inert) {
                        creature.ragdoll.SetState(Ragdoll.State.Standing, true);
                    }
                }
                creature.ragdoll.physicToggle = true;

                if(hasPhysicsModifiers) creature.ragdoll.ClearPhysicModifiers();
                hasPhysicsModifiers = false;

                if(partsKinematic) SetPartsKinematic(false);
                physicsDriving = false;

                creature.locomotion.enabled = !creature.isKilled;

                reset_pos = true;

                Log.Warn("Enabled " + creature.gameObject.name + " " + owning + " " + ragdollPositions);
            } else {
                if(!creature.isKilled) {
                    if(creature.ragdoll.state != Ragdoll.State.Inert) {
                        creature.ragdoll.SetState(Ragdoll.State.Inert, true);
                    }
                }
                creature.ragdoll.physicToggle = false;

                physicsDriving = WantsPhysicsDriving;
                if(physicsDriving) {
                    // No gravity, the pose takes care of that. No drag either, the parts get moved by setting their velocity (see ManagedFixedUpdate)
                    creature.ragdoll.SetPhysicModifier(null, 0, 0, 0, 0);
                    hasPhysicsModifiers = true;

                    SetPartsKinematic(false);
                } else {
                    creature.ragdoll.SetPhysicModifier(null, 0, 0, 99999999, 99999999);
                    hasPhysicsModifiers = true;

                    // The synced pose places the parts every frame. The drag only stops their velocity, joints and the weight of a held weapon
                    // would still pull them back between the frames (the attack swing never fully happens). Kinematic parts can't be moved by physics,
                    // and the held weapon gets pulled along by its joint instead.
                    SetPartsKinematic(true);
                }
                foreach(RagdollPart part in creature.ragdoll.parts) {
                    if(part != null && part.physicBody != null && part.physicBody.rigidBody != null) part.physicBody.rigidBody.maxAngularVelocity = 50f; // Unitys default of 7 rad/s is too slow for swings
                }

                creature.locomotion.enabled = false;

                Log.Warn("Disabled " + creature.gameObject.name);
            }

            if(reset_pos) {
                if(creatureNetworkData != null) {
                    creature.transform.position = creatureNetworkData.position;
                    if(creature.animator != null) creature.animator.rootPosition = creatureNetworkData.position;
                }
            }

            if(creature.locomotion != null && creatureNetworkData != null) {
                creature.locomotion.prevPosition = creatureNetworkData.position;
                creature.locomotion.transform.position = creatureNetworkData.position;
            }
        }

        #region Physics driven ragdoll
        private bool physicsDriving = false;
        private bool physicsDrivingFailed = false;
        private float drivingErrorSince = -1;

        // Only for NPCs close to the local player, the players have their own setup
        private bool WantsPhysicsDriving {
            get { return ModLoader.PhysicsBasedRagdolls && !physicsDrivingFailed && inPhysicsRange && !(this is NetworkPlayerCreature); }
        }

        // Driving a ragdoll with physics keeps all its parts awake and colliding, which is only worth it close to the player.
        // Further away the parts just get placed.
        private bool inPhysicsRange = true;
        private void UpdatePhysicsRange() {
            if(Player.currentCreature == null) return;

            float distanceSqr = (creature.transform.position - Player.currentCreature.transform.position).sqrMagnitude;
            if(inPhysicsRange) {
                float leaveDistance = Config.RAGDOLL_PHYSICS_DISTANCE + Config.RAGDOLL_PHYSICS_DISTANCE_MARGIN;
                if(distanceSqr > leaveDistance * leaveDistance) inPhysicsRange = false;
            } else {
                if(distanceSqr < Config.RAGDOLL_PHYSICS_DISTANCE * Config.RAGDOLL_PHYSICS_DISTANCE) inPhysicsRange = true;
            }
        }

        private void DriveRagdollPhysics() {
            if(!physicsDriving) return;
            if(ragdollPositions == null || ragdollRotations == null) return;
            if(creature == null || !creature.initialized) return;
            if(creatureNetworkData != null && creatureNetworkData.isSpawning) return;

            float error = creature.DriveRagdoll(ragdollPositions, ragdollRotations, positionVelocity);

            // If the parts just don't follow (something else holding them), go back to placing them
            if(error > Config
                .RAGDOLL_PHYSICS_MAX_ERROR) {
                if(drivingErrorSince < 0) {
                    drivingErrorSince = Time.time;
                } else if(Time.time - drivingErrorSince > 2f) {
                    physicsDrivingFailed = true;
                    drivingErrorSince = -1;
                    Log.Warn(Defines.CLIENT, $"Ragdoll of {creature.name} doesn't follow the synced pose with physics (avg error {error:0.00}m, state {creature.ragdoll.state}), placing the parts instead.");
                    UpdateCreature();
                }
            } else {
                drivingErrorSince = -1;
            }
        }
        #endregion

        private bool partsKinematic = false;
        private void SetPartsKinematic(bool kinematic) {
            foreach(RagdollPart part in creature.ragdoll.parts) {
                if(part == null || part.physicBody == null) continue;
                // The root (hips) isn't part of the synced pose, it gets pulled into place by the joints to the other parts, so it has to stay physical
                if(part == creature.ragdoll.rootPart) continue;
                part.physicBody.isKinematic = kinematic;
            }
            partsKinematic = kinematic;
        }

        // Goes over every collider pair of the creature, so only do it when it actually changes (UpdateCreature runs on every ownership / sync change)
        private bool? selfCollision = null;
        private void SetSelfCollision(bool allowCollision) {
            if(selfCollision == allowCollision) return;
            creature.SetSelfCollision(allowCollision);
            selfCollision = allowCollision;
        }
        #endregion

        #region Magic Syncing
        private class CastingInfo {
            public float currentCharge = 0f;
            public SpellCaster caster;
            public SpellCastCharge charge;
            public int casterId;
            public ItemHolderType casterType;
            public string magicId;
            public bool stopped = false;

            public CastingInfo(Creature c, Side side, string magicId, int casterId, ItemHolderType casterType) {
                this.caster = c.GetHand(side).caster;
                if(this.caster.spellInstance != null) {
                    charge = (SpellCastCharge) this.caster.spellInstance;
                    currentCharge = charge.currentCharge;
                }
                this.magicId = magicId;
                this.casterId = casterId;
                this.casterType = casterType;
            }
        }

        private Dictionary<Side, CastingInfo> currentActiveSpells = new Dictionary<Side, CastingInfo>();
        internal void OnSpellUsed(string spellId, Side side) {
            if(!IsSending()) return;
            if(spellId == null || spellId.Length == 0) return;

            if(currentActiveSpells.ContainsKey(side)) {
                if(currentActiveSpells[side].magicId.Equals(spellId)) {
                    return;
                }
            }

            ItemHolderType casterType;
            int casterNetworkId;
            if(SyncFunc.GetCreature(creature, out casterType, out casterNetworkId)) {
                //Log.Debug("Spell: " + creature.name + " " + side + " " + spellId);

                if(currentActiveSpells.ContainsKey(side)) {
                    currentActiveSpells[side] = new CastingInfo(creature, side, spellId, casterNetworkId, casterType);
                } else {
                    currentActiveSpells.Add(side, new CastingInfo(creature, side, spellId, casterNetworkId, casterType));
                }

                new MagicSetPacket(spellId, (byte) side, casterNetworkId, casterType).SendToServerReliable();
            }
        }

        internal void OnSpellStopped(Side side) {
            int casterNetworkId = 0;
            ItemHolderType casterType = ItemHolderType.NONE;

            if(currentActiveSpells.ContainsKey(side)) {
                CastingInfo castingInfo = currentActiveSpells[side];
                casterType = castingInfo.casterType;
                casterNetworkId = castingInfo.casterId;
                currentActiveSpells.Remove(side);
            }

            if(!IsSending()) return;

            if(casterType == ItemHolderType.NONE) if(!SyncFunc.GetCreature(creature, out casterType, out casterNetworkId)) return;

            new MagicSetPacket("", (byte) side, casterNetworkId, casterType).SendToServerReliable();
        }

        private void CheckForMagic() {
            if(currentActiveSpells.Count > 0) {
                foreach(KeyValuePair<Side, CastingInfo> entry in currentActiveSpells) {

                    if(entry.Value.stopped) continue;
                    if(entry.Value.caster.mana.mergeActive) {
                        if(entry.Value.currentCharge != entry.Value.caster.mana.mergeInstance.currentCharge) {
                            new MagicChargePacket(byte.MaxValue, entry.Value.casterId, entry.Value.casterType, entry.Value.caster.mana.mergeInstance.currentCharge, entry.Value.caster.GetShootDirection()).SendToServerUnreliable();

                            entry.Value.currentCharge = entry.Value.caster.mana.mergeInstance.currentCharge;
                        }
                        return; // No need to sync a merge spell twice
                    }else if(!entry.Value.caster.isFiring || entry.Value.caster.intensity <= 0) {
                        entry.Value.stopped = true;
                        Dispatcher.Enqueue(() => {
                            OnSpellStopped(entry.Key);
                        });
                    } else {
                        if(entry.Value.currentCharge != entry.Value.charge.currentCharge) { // Charge changed
                            new MagicChargePacket((byte) entry.Key, entry.Value.casterId, entry.Value.casterType, entry.Value.currentCharge, entry.Value.caster.GetShootDirection()).SendToServerUnreliable();

                            entry.Value.currentCharge = entry.Value.charge.currentCharge;
                        }
                    }
                }
            }
        }
        #endregion
    }
}
