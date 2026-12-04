using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using AMP.Threading;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Data.Sync {
    public class CreatureNetworkData : NetworkData {
        #region Values
        public int networkedId = 0;
        
        public string creatureType;
        public string containerID;
        public byte factionId;
        
        internal Vector3 velocity = Vector3.zero;
        internal float rotationYVel = 0f;
        public Vector3 position;
        internal float rotationY;
        
        internal Vector3[] ragdollPositions = null;
        internal Quaternion[] ragdollRotations = null;
        internal Vector3[] ragdollVelocity;
        internal Vector3[] ragdollAngularVelocity;
        
        internal bool loaded = false;
        
        internal bool isSpawning = false;
        internal volatile bool awaitingDespawn;
        public int clientsideId = 0;
        public bool staticOwner = false;

        // Current stance and idle pose of the creature (ids of the StanceData / IdlePose), synced by the owner
        public string stanceId = "";
        public string idlePoseId = "";
        public Creature creature;
        private NetworkCreature _networkCreature;
        internal NetworkCreature networkCreature {
            get {
                if (_networkCreature == null && creature != null) _networkCreature = creature.GetComponent<NetworkCreature>();
                return _networkCreature;
            }
        }
        
        internal int clientTarget = 0;
        
        internal float maxHealth = 100;
        public float health = 100;
        
        internal float height = 2f;
        
        internal string[] equipment = new string[0];
        internal Color[] colors = new Color[0];
        internal string ethnicGroup;
        
        internal ClientData lastDamager;
        private Dictionary<int, int> acceptedHealthSequences;
        private ConditionalWeakTable<CollisionInstance, DamageContact> damageContacts;
        
        internal long lastRagdollTimestamp = 0;
        #endregion
        
        #region Packet Parsing
        internal void Apply(CreatureSpawnPacket p) {
            networkedId = p.creatureId;
            clientsideId = p.clientsideId;
            creatureType = p.type;
            containerID = p.container;
            factionId = p.factionId;
            position = p.position;
            rotationY = p.rotationY;
            health = p.health;
            maxHealth = p.maxHealth;
            height = p.height;

            equipment = p.equipment;
            colors = p.colors;
            ethnicGroup = p.ethnicGroup;
        }
        
        internal void Apply(CreaturePositionPacket p) {
            if (isSpawning) return;
            if (ragdollPositions != null) {
                ragdollPositions = null;
                ragdollRotations = null;
                if (networkCreature != null) networkCreature?.SetRagdollInfo(null, null);
            }
            position = p.position;
            rotationY = p.rotationY;
        }
        
        internal override void ApplyQueuedPosition() {
            ApplyPositionToCreature();
        }

        internal void ApplyPositionToCreature() {
            if (creature == null) return;
            if (networkCreature == null) this.StartNetworking();
            if (networkCreature.IsSending()) return;

            if (ragdollPositions != null && ragdollRotations != null) networkCreature.SetRagdollInfo(ragdollPositions, ragdollRotations);

            networkCreature.targetPos = position;
            creature.transform.eulerAngles = new Vector3(0, rotationY, 0);

            // Keeps the creature updating (NetworkCreature.ManagedUpdate). This already runs on the main thread, so no need to queue it
            creature.lastInteractionTime = Time.time;
        }
        
        internal void Apply(CreatureRagdollPacket p) {
            position = p.position;

            if (p.ragdollPositions.Length == 0
              || p.ragdollRotations.Length == 0) {
                ragdollPositions = null;
                ragdollRotations = null;
            } else {
                ragdollPositions = p.ragdollPositions;
                ragdollRotations = p.ragdollRotations;
            }
        }
        
        internal bool Apply(CreatureHealthSetPacket p) {
            bool gotKilled = health > 0 && p.health <= 0;
            health = p.health;
            return gotKilled;
        }

        internal bool TryAcceptHealthSequence(int clientId, int sequence) {
            if(sequence <= 0) return false;
            if(acceptedHealthSequences == null) acceptedHealthSequences = new Dictionary<int, int>();
            if(acceptedHealthSequences.TryGetValue(clientId, out int last) && sequence <= last) return false;
            acceptedHealthSequences[clientId] = sequence;
            return true;
        }

        internal bool TryRecordDamageContact(CollisionInstance collision) {
            if(collision == null || collision.damageStruct.damager == null) return true;
            if(damageContacts == null) damageContacts = new ConditionalWeakTable<CollisionInstance, DamageContact>();
            return damageContacts.GetValue(collision, _ => new DamageContact()).TryRecord(collision.damageStruct);
        }

        private sealed class DamageContact {
            private float hitTime = float.NegativeInfinity;
            private float physicsTime;
            private RagdollPart part;
            private DamageStruct.Penetration penetration;
            private bool deep;

            internal bool TryRecord(DamageStruct hit) {
                float currentPhysicsTime = Time.fixedTime;
                if(hitTime == hit.time && physicsTime == currentPhysicsTime && part == hit.hitRagdollPart &&
                   penetration == hit.penetration && deep == hit.penetrationDeepReached) return false;

                hitTime = hit.time;
                physicsTime = currentPhysicsTime;
                part = hit.hitRagdollPart;
                penetration = hit.penetration;
                deep = hit.penetrationDeepReached;
                return true;
            }
        }
        
        internal void ApplyHealthToCreature() {
            if (creature != null) {
                creature.currentHealth = health;

                //Log.Debug($"Creature {clientsideCreature.creatureId} is now at health {health}.");

                if (health <= 0 && !isSpawning) {
                    networkCreature?.UpdateCreature();
                }
            }
        }
        
        internal void UpdatePositionFromCreature() {
            if (creature == null) return;

            if (creature.IsRagdolled()) {
                creature.ReadRagdoll(out ragdollPositions, out ragdollRotations, out ragdollVelocity, out ragdollAngularVelocity, readMeshBones: true);
            } else {
                ragdollPositions = null;
                ragdollRotations = null;
                ragdollVelocity = null;
                ragdollAngularVelocity = null;
            }
            position = creature.transform.position;
            rotationY = creature.transform.eulerAngles.y;

            velocity = creature.ragdoll.IsPhysicsEnabled() ? creature.ragdoll.rootPart.physicBody.velocity : creature.currentLocomotion.physicBody.velocity;
            rotationYVel = creature.ragdoll.IsPhysicsEnabled() ? creature.ragdoll.rootPart.physicBody.angularVelocity.y : creature.currentLocomotion.physicBody.angularVelocity.y;

            RecalculateDataTimestamp();
        }
        #endregion

        internal void DetachReplica() {
            creature = null;
            _networkCreature = null;
        }

        public void DespawnLocally() {
            networkCreature?.UnregisterEvents();
            Despawn();
        }
        
        public void Despawn() {
            creature?.Despawn();
        }
        
        #region Ownership stuff
        internal void RequestOwnership(bool staticOwner = false) {
            if(networkedId <= 0) return;
            if(this.staticOwner && clientsideId <= 0) return;
            
            if(clientsideId <= 0){
                clientsideId = ModManager.clientSync.syncData.currentClientCreatureId++;
                new CreatureOwnerPacket(networkedId, true, staticOwner).SendToServerReliable();
            }
        }
        
        /// <summary>
        /// Checks if there is a static ownership of the creature and turns it into a soft one
        /// This happens when letting go of the creature and other players could take over again
        /// </summary>
        internal void ConvertToSoftOwnership() {
            if(networkedId <= 0) return;
            if(!this.staticOwner) return;
            if(clientsideId <= 0) return;
            
            new CreatureOwnerPacket(networkedId, true, false).SendToServerReliable();
        }
        
        internal void SetOwnership(bool owner, bool staticOwner = false) {
            bool wasOwner = clientsideId > 0;
            if(owner) {
                if(clientsideId <= 0) clientsideId = ModManager.clientSync.syncData.currentClientCreatureId++;
            } else {
                clientsideId = 0;
                awaitingDespawn = false;
            }
            this.staticOwner = staticOwner;

            if (isSpawning) return;

            Dispatcher.Enqueue(() => {
                // While we owned it, nothing updated the target position, so it's still from when the networking started (usually the spawn).
                // Start from where the creature is right now instead, otherwise it snaps back there until the new owner sends its position.
                if(wasOwner && !owner && creature != null && networkCreature != null) {
                    UpdatePositionFromCreature();
                    networkCreature.targetPos = position;
                }
                networkCreature?.UpdateCreature();
            });
        }
        #endregion
    }
}
