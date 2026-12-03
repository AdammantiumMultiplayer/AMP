using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.BURNING_GRASP)]
    public class BurningGraspPacket : AMPPacket {
        [SyncedVar] public int targetId;
        [SyncedVar] public int casterId;
        [SyncedVar] public int avatarGeneration;
        [SyncedVar] public Side side;
        [SyncedVar] public float heat;
        [SyncedVar] public float damage;

        internal static bool IsValidAmount(float amount) => amount >= 0f && amount <= 100f;

        private bool IsValid() =>
            targetId > 0 && avatarGeneration > 0 && (side == Side.Left || side == Side.Right) &&
            IsValidAmount(heat) && IsValidAmount(damage) && ((heat > 0f) != (damage > 0f));

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.netclient != client || !IsValid()) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client ||
                   !ModManager.clientInstance.allowTransmission || LevelInfo.IsLoading() ||
                   !sync.syncData.owningCreatures.Contains(targetId) ||
                   !sync.syncData.creatures.TryGetValue(targetId, out var target) || target.awaitingDespawn || target.isSpawning ||
                   target.networkCreature?.IsSending() != true) return;

                var caster = sync.syncData.myPlayerData;
                if(casterId == client.ClientId) {
                    if(heat > 0f) return;
                } else if(!sync.syncData.players.TryGetValue(casterId, out caster)) return;
                if(caster.HasAvatar(avatarGeneration)) BurningGraspSync.Apply(target.creature, this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || !client.greeted || !IsValid() ||
               !session.creatures.TryGetValue(targetId, out var target)) return true;

            var caster = client.player;
            lock(caster) {
                if(!caster.HasAvatar(avatarGeneration)) return true;
            }
            lock(target) {
                // A grab can transfer ownership while a suppressed damage tick is in flight.
                if(target.health <= 0 || !session.creature_owner.TryGetValue(targetId, out int ownerId) ||
                   (ownerId == client.ClientId && heat > 0f) || !(server.GetClientById(ownerId) is ClientData owner)) return true;
                casterId = client.ClientId;
                server.SendTo(owner, this);
            }
            return true;
        }
    }
}
