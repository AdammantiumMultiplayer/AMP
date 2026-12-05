using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using System.Linq;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.FOCUS_GRAVITY_PUSH)]
    public class FocusGravityPushPacket : AMPPacket {
        internal const int MaxPushLevel = 16;
        internal const int MaxParts = 24;
        internal const float MaxForce = 100f;
        [SyncedVar] public int casterId;
        [SyncedVar] public int avatarGeneration;
        [SyncedVar] public int targetId;
        [SyncedVar] public Side side;
        [SyncedVar] public Vector3 origin;
        [SyncedVar(true)] public Vector3 velocity;
        [SyncedVar(true)] public float force;
        [SyncedVar] public int pushLevel;
        [SyncedVar] public string[] hitParts = Array.Empty<string>();

        internal static bool IsValidVelocity(Vector3 velocity) {
            float squared = velocity.sqrMagnitude;
            return squared > 0.001f && squared <= 2500f;
        }

        internal static bool IsValidPart(string name) => !string.IsNullOrEmpty(name) && name.Length <= 96;

        private bool IsValid() {
            return targetId > 0 && avatarGeneration > 0 && (side == Side.Left || side == Side.Right) &&
                IsValidVelocity(velocity) && pushLevel >= 0 && pushLevel <= MaxPushLevel &&
                origin.sqrMagnitude <= 10000000000f && force >= 0f && force <= MaxForce &&
                hitParts != null && hitParts.Length <= MaxParts && hitParts.All(IsValidPart) &&
                hitParts.Distinct().Count() == hitParts.Length;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.netclient != client || !FocusGravitySync.Available || !IsValid()) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client ||
                   ModManager.clientInstance.allowTransmission != true || LevelInfo.IsLoading() ||
                   !sync.syncData.players.TryGetValue(casterId, out var caster) || !caster.HasAvatar(avatarGeneration) ||
                   !sync.syncData.owningCreatures.Contains(targetId) ||
                   !sync.syncData.creatures.TryGetValue(targetId, out var target) || target.awaitingDespawn ||
                   target.networkCreature?.IsSending() != true) return;
                FocusGravitySync.Apply(target.creature, caster.creature, this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || !IsValid() || !session.creatures.TryGetValue(targetId, out var target)) return true;
            var caster = client.player;
            lock(caster) {
                if(!caster.HasAvatar(avatarGeneration)) return true;
            }
            lock(target) {
                if(target.health <= 0 ||
                   !session.creature_owner.TryGetValue(targetId, out int ownerId) || ownerId == client.ClientId ||
                   !(server.GetClientById(ownerId) is ClientData owner)) return true;
                casterId = client.ClientId;
                server.SendTo(owner, this);
            }
            return true;
        }
    }
}

