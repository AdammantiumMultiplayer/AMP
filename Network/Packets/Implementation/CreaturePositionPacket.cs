using AMP.Network.Data.Sync;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition(false, (byte) PacketType.CREATURE_POSITION)]
    public class CreaturePositionPacket : CreaturePosePacket {
        [SyncedVar]       public Vector3 position;
        [SyncedVar(true)] public float   rotationY;

        public CreaturePositionPacket() { }

        public CreaturePositionPacket(int creatureId, Vector3 position, float rotationY) {
            this.creatureId = creatureId;
            this.position   = position;
            this.rotationY   = rotationY;
        }

        public CreaturePositionPacket(CreatureNetworkData cnd)
            : this(creatureId: cnd.networkedId
                  , position:  cnd.position
                  , rotationY: cnd.rotationY
                  ) {
            poseOwnerRevision = cnd.poseOwnerRevision;
            poseSequence = cnd.sentPoseSequence;
        }

        internal override void ApplyPose(CreatureNetworkData creature, bool predict) {
            creature.position = position;
            creature.rotationY = rotationY;
            creature.ragdollPositions = null;
            creature.ragdollRotations = null;
            creature.ragdollVelocity = null;
            creature.ragdollAngularVelocity = null;
        }
    }
}
