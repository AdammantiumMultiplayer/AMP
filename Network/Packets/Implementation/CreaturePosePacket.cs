using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    public abstract class CreaturePosePacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public int poseOwnerRevision;
        [SyncedVar] public int poseSequence;
        [SyncedVar] public bool transition;

        internal virtual bool IsRagdoll => false;
        internal abstract void ApplyPose(CreatureNetworkData creature, bool predict);

        internal bool IsNewerThan(int revision, int sequence) {
            return poseSequence > 0 && (poseOwnerRevision > revision ||
                   (poseOwnerRevision == revision && poseSequence > sequence));
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || poseOwnerRevision <= 0 || poseSequence <= 0) return true;
            if(transition) {
                // Keep reliable transitions behind the matching spawn and ownership messages.
                Dispatcher.Enqueue(() => {
                    if(ModManager.clientSync == sync && sync.syncData.creatures.TryGetValue(creatureId, out var creature))
                        creature.ApplyRemotePose(this);
                });
            } else if(sync.syncData.creatures.TryGetValue(creatureId, out var creature)) {
                creature.QueuePose(this);
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(!session.creatures.TryGetValue(creatureId, out var creature)) return true;
            lock(creature) {
                if(!session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId ||
                   poseOwnerRevision != creature.poseOwnerRevision ||
                   !IsNewerThan(creature.poseOwnerRevision, creature.lastPoseSequence)) return true;

                transition |= creature.lastPoseSequence == 0 || IsRagdoll != (creature.ragdollPositions != null);
                creature.ApplyPose(this, predict: false);
                if(transition) server.SendReliableToAllExcept(this, client.ClientId);
                else server.SendUnreliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
