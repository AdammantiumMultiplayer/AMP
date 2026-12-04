using AMP.Network.Data.Sync;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition(false, (byte) PacketType.CREATURE_RAGDOLL)]
    public class CreatureRagdollPacket : CreaturePosePacket {
        [SyncedVar]       public long         timestamp; // This Timestamp is the client timestamp including the server time offset, so its basically the server time
        [SyncedVar]       public Vector3      position;
        [SyncedVar(true)] public float        rotationY;
        [SyncedVar(true)] public float        rotationYVel;
        [SyncedVar(true)] public Vector3      velocity;
        [SyncedVar(true)] public Vector3[]    ragdollPositions;
        [SyncedVar(true)] public Quaternion[] ragdollRotations;
        [SyncedVar(true)] public Vector3[]    velocities;
        [SyncedVar(true)] public Vector3[]    angularVelocities;

        public CreatureRagdollPacket() { }

        public CreatureRagdollPacket(long timestamp, int creatureId, Vector3 position, float rotationY, Vector3 velocity, float rotationYVel, Vector3[] ragdollPositions, Quaternion[] ragdollRotations, Vector3[] velocities, Vector3[] angularVelocities) {
            this.timestamp    = timestamp;
            this.creatureId   = creatureId;
            this.position     = position;
            this.rotationY    = rotationY;
            this.velocity     = velocity;
            this.rotationYVel = rotationYVel;
            this.ragdollPositions  = ragdollPositions;
            this.ragdollRotations  = ragdollRotations;
            this.velocities        = velocities;
            this.angularVelocities = angularVelocities;
        }

        public CreatureRagdollPacket(CreatureNetworkData cnd) 
            : this( timestamp:    cnd.dataTimestamp
                  , creatureId:   cnd.networkedId
                  , position:     cnd.position
                  , rotationY:    cnd.rotationY
                  , velocity:     cnd.velocity
                  , rotationYVel: cnd.rotationYVel
                  , ragdollPositions:  cnd.ragdollPositions
                  , ragdollRotations:  cnd.ragdollRotations
                  , velocities:        cnd.ragdollVelocity
                  , angularVelocities: cnd.ragdollAngularVelocity
                  ) {
            poseOwnerRevision = cnd.poseOwnerRevision;
            poseSequence = cnd.sentPoseSequence;
        }

        internal override bool IsRagdoll => ragdollPositions?.Length > 0 && ragdollPositions.Length == ragdollRotations?.Length;

        internal override void ApplyPose(CreatureNetworkData creature, bool predict) {
            creature.position = position;
            creature.rotationY = rotationY;
            creature.velocity = velocity;
            creature.rotationYVel = rotationYVel;
            creature.dataTimestamp = timestamp;
            creature.ragdollPositions = IsRagdoll ? ragdollPositions : null;
            creature.ragdollRotations = IsRagdoll ? ragdollRotations : null;
            creature.ragdollVelocity = velocities;
            creature.ragdollAngularVelocity = angularVelocities;

            if(!predict || !IsRagdoll) return;
            float compensation = NetworkData.GetCompensationFactor(timestamp);
            if(!ModManager.safeFile.modSettings.ShouldPredict(compensation)) return;

            creature.position = NetworkData.Compensate(position, velocity, compensation);
            creature.rotationY = NetworkData.Compensate(rotationY, rotationYVel * Mathf.Rad2Deg, compensation);
            creature.ragdollPositions = (Vector3[])ragdollPositions.Clone();
            creature.ragdollRotations = (Quaternion[])ragdollRotations.Clone();
            for(int i = 0; i < ragdollPositions.Length && i < (velocities?.Length ?? 0); i++) {
                // The part positions are relative to the root, so subtract its velocity.
                creature.ragdollPositions[i] = NetworkData.Compensate(ragdollPositions[i], velocities[i] - velocity, compensation);
            }
            for(int i = 0; i < ragdollRotations.Length && i < (angularVelocities?.Length ?? 0); i++) {
                creature.ragdollRotations[i] = NetworkData.Compensate(ragdollRotations[i], angularVelocities[i], compensation);
            }
        }
    }
}
