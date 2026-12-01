using AMP.Threading;
using AMP.Datatypes;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition(false, (byte) PacketType.CREATURE_HAND_FINGERS)]
    public class HandPositionPacket : AMPPacket {
        [SyncedVar]       public int    creatureId;
        [SyncedVar]       public byte   creatureType;
        [SyncedVar]       public byte   side;
        [SyncedVar(true)] public float  thumbWeight;
        [SyncedVar(true)] public float  indexWeight;
        [SyncedVar(true)] public float  middleWeight;
        [SyncedVar(true)] public float  ringWeight;
        [SyncedVar(true)] public float  littleWeight;
        [SyncedVar]       public int    avatarGeneration;

        public HandPositionPacket() { }

        public HandPositionPacket(int creatureId, byte creatureType, byte side, float thumbWeight, float indexWeight, float middleWeight, float ringWeight, float littleWeight) {
            this.creatureId   = creatureId;
            this.creatureType = creatureType;
            this.side         = side;
            this.thumbWeight  = thumbWeight;
            this.indexWeight  = indexWeight;
            this.middleWeight = middleWeight;
            this.ringWeight   = ringWeight;
            this.littleWeight = littleWeight;
        }

        public HandPositionPacket(CreatureNetworkData ind, Side side) {
            this.creatureId   = ind.networkedId;
            this.creatureType = (byte) ItemHolderType.CREATURE;
            this.side         = (byte) side;

            ReadHand(ind.creature.GetHand(side));
        }

        public HandPositionPacket(PlayerNetworkData ind, Side side) {
            this.creatureId   = ind.clientId;
            this.creatureType = (byte)ItemHolderType.PLAYER;
            this.side         = (byte)side;
            this.avatarGeneration = ind.avatarGeneration;

            ReadHand(ind.creature.GetHand(side));
        }

        private void ReadHand(RagdollHand ragdollHand) {
            if(ragdollHand != null && ragdollHand.poser != null) {
                thumbWeight  = ragdollHand.poser.thumbCloseWeight;
                indexWeight  = ragdollHand.poser.indexCloseWeight;
                middleWeight = ragdollHand.poser.middleCloseWeight;
                ringWeight   = ragdollHand.poser.ringCloseWeight;
                littleWeight = ragdollHand.poser.littleCloseWeight;
            }
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(creatureType == (byte) ItemHolderType.PLAYER) {
                sync?.QueueAvatarUpdate(creatureId, avatarGeneration, player => ApplyHand(player.creature));
            } else if(creatureType == (byte) ItemHolderType.CREATURE && sync != null &&
                      sync.syncData.creatures.TryGetValue(creatureId, out var npc)) {
                Creature creature = npc.creature;
                Dispatcher.Enqueue(() => ApplyHand(creature));
            }

            return true;
        }

        private void ApplyHand(Creature creature) {
            if(creature == null) return;
            RagdollHand hand = creature.GetHand((Side) side);
            if(hand == null || hand.poser == null) return;
            hand.AttachFingerMeshBoneToRagdoll();
            hand.poser.UpdatePoseThumb(thumbWeight);
            hand.poser.UpdatePoseIndex(indexWeight);
            hand.poser.UpdatePoseMiddle(middleWeight);
            hand.poser.UpdatePoseRing(ringWeight);
            hand.poser.UpdatePoseLittle(littleWeight);
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(creatureType == (byte) ItemHolderType.PLAYER) {
                if(creatureId != client.ClientId) return true;
                var player = client.player;
                lock(player) {
                    if(player.HasAvatar(avatarGeneration)) server.SendToAllExcept(this, client.ClientId);
                }
            } else {
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
