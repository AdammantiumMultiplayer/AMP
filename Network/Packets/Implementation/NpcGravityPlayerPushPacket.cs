using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_GRAVITY_PLAYER_PUSH)]
    public class NpcGravityPlayerPushPacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public int playerId;
        [SyncedVar] public int avatarGeneration;
        [SyncedVar] public Vector3 velocityChange;

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            float magnitudeSquared = velocityChange.sqrMagnitude;
            if(session == null || playerId == client.ClientId || !(magnitudeSquared > 0f) ||
               float.IsInfinity(magnitudeSquared) ||
               !session.creatures.ContainsKey(creatureId) ||
               !session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId) return true;

            var target = session.GetClientById(playerId);
            if(target == null) return true;
            var avatar = target.player;
            lock(avatar) {
                if(avatar.HasAvatar(avatarGeneration) && avatar.health > 0f) server.SendReliableTo(target, this);
            }
            return true;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || client.ClientId != playerId) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.allowTransmission != true ||
                   LevelInfo.IsLoading()) return;
                var avatar = sync.syncData.myPlayerData;
                var creature = avatar.creature;
                if(!avatar.HasAvatar(avatarGeneration) || creature == null || creature != Player.currentCreature ||
                   !creature.initialized || creature.isKilled) return;
                var body = creature.player?.locomotion?.physicBody;
                if(body == null) return;

                body.AddForce(velocityChange, ForceMode.VelocityChange);
                LogPush("applied");
            });
            return true;
        }

        internal void LogPush(string action) {
            Log.Debug(Defines.CLIENT, $"NPC {creatureId} Gravity push {action} for player {playerId} (avatar {avatarGeneration}): {velocityChange.ToString("F2")}.");
        }

    }
}
