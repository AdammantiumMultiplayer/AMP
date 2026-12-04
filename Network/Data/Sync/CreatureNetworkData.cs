using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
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
        
        internal int poseOwnerRevision;
        internal int lastPoseSequence;
        internal int sentPoseSequence;
        private CreaturePosePacket pendingPose;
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
        
        internal void SetPoseOwnerRevision(int revision) {
            if(revision <= poseOwnerRevision) return;
            poseOwnerRevision = revision;
            lastPoseSequence = 0;
            sentPoseSequence = 0;
        }

        internal bool IsPoseTransition(bool ragdolled) {
            return sentPoseSequence == 0 || ragdolled != (ragdollPositions != null);
        }

        internal void QueuePose(CreaturePosePacket packet) {
            lock(this) {
                if(pendingPose != null && !packet.IsNewerThan(pendingPose.poseOwnerRevision, pendingPose.poseSequence)) return;
                pendingPose = packet;
            }
            QueuePositionApply();
        }

        internal override void ApplyQueuedPosition() {
            CreaturePosePacket packet;
            lock(this) {
                packet = pendingPose;
                pendingPose = null;
            }
            var sync = ModManager.clientSync;
            if(packet == null || sync == null || !sync.syncData.creatures.TryGetValue(networkedId, out var current) ||
               current != this) return;

            ApplyRemotePose(packet);
        }

        internal void ApplyRemotePose(CreaturePosePacket packet) {
            if(clientsideId > 0 || !packet.IsNewerThan(poseOwnerRevision, lastPoseSequence)) return;
            ApplyPose(packet, predict: true);
            if(!isSpawning) ApplyPositionToCreature();
        }

        internal void ApplyPose(CreaturePosePacket packet, bool predict) {
            SetPoseOwnerRevision(packet.poseOwnerRevision);
            lastPoseSequence = packet.poseSequence;
            packet.ApplyPose(this, predict);
        }

        internal void ApplyPositionToCreature() {
            if (creature == null) return;
            if (networkCreature == null) this.StartNetworking();
            if (networkCreature.IsSending()) return;

            networkCreature.targetPos = position;
            networkCreature.SetRagdollInfo(ragdollPositions, ragdollRotations);
            creature.transform.eulerAngles = new Vector3(0, rotationY, 0);

            // Keeps the creature updating (NetworkCreature.ManagedUpdate). This already runs on the main thread, so no need to queue it
            creature.lastInteractionTime = Time.time;
        }
        
        internal bool Apply(CreatureHealthSetPacket p) {
            return SetHealth(p.health);
        }
        
        internal bool Apply(CreatureHealthChangePacket p) {
            return SetHealth(health + p.change);
        }
        
        private bool SetHealth(float newHealth) {
            bool gotKilled = (health > 0 && newHealth <= 0);
            
            health = newHealth;

            return gotKilled;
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

            // Keep our last pose until the new owner's first update arrives.
            if(wasOwner && !owner && creature != null && networkCreature != null) {
                UpdatePositionFromCreature();
                networkCreature.targetPos = position;
            }
            networkCreature?.UpdateCreature();
        }
        #endregion
    }
}
