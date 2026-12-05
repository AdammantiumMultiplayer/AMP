using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.LIGHTNING_STUN)]
    public class LightningStunPacket : AMPPacket {
        [SyncedVar] public int targetId;
        [SyncedVar] public int casterId;
        [SyncedVar] public int avatarGeneration;
        [SyncedVar] public float duration;

        private bool IsValid() => targetId > 0 && avatarGeneration > 0 && duration > 0f && duration <= LightningStunSync.MaxDuration;

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.netclient != client || !IsValid()) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client ||
                   !ModManager.clientInstance.allowTransmission || LevelInfo.IsLoading() ||
                   !sync.syncData.players.TryGetValue(casterId, out var caster) || !caster.HasAvatar(avatarGeneration) ||
                   !sync.syncData.owningCreatures.Contains(targetId) ||
                   !sync.syncData.creatures.TryGetValue(targetId, out var target) || target.awaitingDespawn ||
                   target.networkCreature?.IsSending() != true) return;
                LightningStunSync.Apply(target.creature, this);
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
                if(target.health <= 0 || !session.creature_owner.TryGetValue(targetId, out int ownerId) ||
                   ownerId == client.ClientId || !(server.GetClientById(ownerId) is ClientData owner)) return true;
                casterId = client.ClientId;
                server.SendTo(owner, this);
            }
            return true;
        }
    }
}
