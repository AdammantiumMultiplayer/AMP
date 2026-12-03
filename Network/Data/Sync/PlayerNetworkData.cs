using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using System;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Data.Sync {
    public class PlayerNetworkData : NetworkData {
        #region Values
        internal int clientId = 0;
        internal string name = "";
        
        internal string creatureId = "HumanMale";
        internal float height = 1.8f;
        
        internal Vector3 handLeftPos = Vector3.zero;
        internal Vector3 handLeftRot = Vector3.zero;
        
        internal Vector3 handRightPos = Vector3.zero;
        internal Vector3 handRightRot = Vector3.zero;
        
        internal Vector3 headPos = Vector3.zero;
        internal Vector3 headRot = Vector3.zero;
        
        internal Vector3 velocity = Vector3.zero;
        internal float rotationYVel = 0f;
        internal Vector3 position = Vector3.zero;
        public Vector3 Position { get { return position; } }
        
        internal float rotationY   = 0f;
        public float RotationY { get { return rotationY; } }
        
        internal Vector3[] ragdollPositions;
        internal Quaternion[] ragdollRotations;
        internal Vector3[] ragdollVelocity;
        internal Vector3[] ragdollAngularVelocity;
        
        public float health = 1f;
        
        internal string[] equipment = new string[0];
        internal Color[] colors;
        internal string ethnicGroup;
        internal bool HasAppearance => colors != null;
        
        // Client only stuff
        internal bool isSpawning = false;
        internal float spawnStartTime = 0;
        internal int spawnRequest = 0; // Gets increased on every spawn attempt and reset, so spawns that finish too late can be thrown away
        internal Creature creature;
        private NetworkPlayerCreature _networkCreature;
        internal NetworkPlayerCreature networkCreature {
            get {
                if(_networkCreature == null && creature != null) _networkCreature = creature.GetComponent<NetworkPlayerCreature>();
                return _networkCreature;
            }
        }
        
        internal long lastRagdollTimestamp = 0;
        internal bool receivedPos = false;

        internal float[] lastSentHandWeightsLeft  = null;
        internal float[] lastSentHandWeightsRight = null;
        
        public string uniqueId = "";
        
        internal ClientData lastDamager;
        internal int avatarGeneration;
        internal MadluFocusPacket.FocusKind madluFocusLeft;
        internal MadluFocusPacket.FocusKind madluFocusRight;
        private bool avatarRetired;
        #endregion
        
        #region Packet Generation and Reading
        internal bool HasAvatar(int generation) {
            return generation > 0 && avatarGeneration == generation && !avatarRetired;
        }

        internal bool RetireAvatar(int generation) {
            if(!HasAvatar(generation)) return false;
            avatarRetired = true;
            receivedPos = false;
            return true;
        }

        internal bool Apply(PlayerDataPacket p, bool remote = false) {
            if(p.avatarGeneration <= 0 || p.avatarGeneration < avatarGeneration ||
               (p.avatarGeneration == avatarGeneration && avatarRetired)) return false;
            if(p.avatarGeneration != avatarGeneration) {
                if(remote && (creature != null || isSpawning)) Despawn();
                avatarGeneration = p.avatarGeneration;
                madluFocusLeft = madluFocusRight = MadluFocusPacket.FocusKind.None;
                avatarRetired = false;
                receivedPos = false;
                lastRagdollTimestamp = 0;
                ragdollPositions = ragdollVelocity = ragdollAngularVelocity = null;
                ragdollRotations = null;
                handLeftPos = handLeftRot = handRightPos = handRightRot = headPos = headRot = Vector3.zero;
                equipment = Array.Empty<string>();
                colors = null;
                ethnicGroup = "";
                health = 1f;
                lastDamager = null;
            }

            clientId   = p.clientId;
            name       = p.name;

            creatureId = p.creatureId;
            height     = p.height;

            if(!receivedPos) {
                position  = p.playerPos;
                rotationY = p.playerRotY;
            }

            uniqueId  = p.uniqueId;
            return true;
        }

        internal bool Apply(PlayerEquipmentPacket p) {
            if(p.colors == null || p.colors.Length != 6) return false;
            colors      = p.colors;
            equipment   = p.equipment ?? Array.Empty<string>();
            ethnicGroup = p.ethnicGroup;
            return true;
        }

        internal void Apply(PlayerPositionPacket p) {
            handLeftPos  = p.handLeftPos;
            handLeftRot  = p.handLeftRot;

            handRightPos = p.handRightPos;
            handRightRot = p.handRightRot;

            headPos      = p.headPos;
            headRot      = p.headRot;

            position     = p.position;
            rotationY    = p.rotationY;

            receivedPos = true;
        }

        internal void Apply(PlayerRagdollPacket p) {
            position = p.position;
            rotationY = p.rotationY;

            if(p.ragdollPositions == null || p.ragdollPositions.Length == 0 ||
               p.ragdollRotations == null || p.ragdollRotations.Length == 0) {
                ragdollPositions       = null;
                ragdollRotations       = null;
                ragdollVelocity        = null;
                ragdollAngularVelocity = null;
            } else {
                ragdollPositions       = p.ragdollPositions;
                ragdollRotations       = p.ragdollRotations;
                ragdollVelocity        = p.velocities;
                ragdollAngularVelocity = p.angularVelocities;
            }

            receivedPos = true;
        }

        internal override void ApplyQueuedPosition() {
            ModManager.clientSync?.MovePlayer(this);
        }

        internal bool Apply(PlayerHealthSetPacket p) {
            float newHealth = p.health;

            bool gotKilled = (health > 0 && newHealth <= 0);

            health = newHealth;

            return gotKilled;
        }
        #endregion


        internal void UpdatePositionFromCreature() {
            rotationY = Player.local.head.transform.eulerAngles.y;
            rotationYVel = Player.currentCreature.ragdoll.IsPhysicsEnabled() ? Player.currentCreature.ragdoll.rootPart.physicBody.angularVelocity.y : Player.currentCreature.currentLocomotion.physicBody.angularVelocity.y;
            
            position = Player.currentCreature.transform.position;
            velocity = Player.currentCreature.ragdoll.IsPhysicsEnabled() ? Player.currentCreature.ragdoll.rootPart.physicBody.velocity : Player.currentCreature.currentLocomotion.physicBody.velocity;

            if(Config.PLAYER_FULL_BODY_SYNCING) {
                Player.currentCreature.ReadRagdoll(positions: out ragdollPositions
                                                  , rotations: out ragdollRotations
                                                  , velocity: out ragdollVelocity
                                                  , angularVelocity: out ragdollAngularVelocity
                                                  , animJawBone: true
                                                  );
            } else {
                velocity = Player.local.locomotion.physicBody.velocity;

                handLeftPos = Player.currentCreature.ragdoll.ik.handLeftTarget.position - position;
                handLeftRot = Player.currentCreature.ragdoll.ik.handLeftTarget.eulerAngles;

                handRightPos = Player.currentCreature.ragdoll.ik.handRightTarget.position - position;
                handRightRot = Player.currentCreature.ragdoll.ik.handRightTarget.eulerAngles;

                headPos = Player.currentCreature.ragdoll.headPart.transform.position;
                headRot = Player.currentCreature.ragdoll.headPart.transform.eulerAngles;
            }

            RecalculateDataTimestamp();
        }

        internal void Despawn() {
            Creature c = creature;
            NetworkPlayerCreature network = _networkCreature;
            
            creature = null;
            _networkCreature = null;
            isSpawning = false;
            spawnRequest++; // Makes a spawn that is still running get thrown away once it finishes

            if(c == null) return;
            try {
                if(network == null) network = c.GetComponent<NetworkPlayerCreature>();
                network?.UnregisterEvents();
                // Remote merges need the stand-in hand to unload.
                if(c.mana != null) AMP.GameInteraction.RemoteSpellMerge.UnloadMerge(c.mana);
            } catch(Exception e) {
                Log.Err(Defines.CLIENT, $"Couldn't fully tear down the remote avatar for {name} ({clientId}).\n{e}");
            }

            try {
                c.Despawn();
            } catch(Exception) {
                try {
                    GameObject.Destroy(c.gameObject);
                } catch(Exception) { }
            }
        }
    }
}
