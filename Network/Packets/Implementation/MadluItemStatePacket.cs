using AMP.Datatypes;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using System.Linq;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.MADLU_ITEM_STATE)]
    public class MadluItemStatePacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public byte state;
        [SyncedVar(true)] public float value;
        [SyncedVar(true)] public float secondaryValue;
        [SyncedVar(true)] public Vector3 position;
        [SyncedVar(true)] public Quaternion rotation = Quaternion.identity;
        [SyncedVar(true)] public Vector3 velocity;
        [SyncedVar] public int targetId;
        [SyncedVar] public ItemHolderType targetType;
        [SyncedVar] public string targetPart = "";
        [SyncedVar(true)] public Vector3 targetOffset;
        [SyncedVar] public int[] targets = Array.Empty<int>();

        internal static bool IsSupportedItem(string itemType) {
            return itemType == "MadluChainblade" || itemType == "MadluClaws" || itemType == "MadluFlail" ||
                itemType == "MadluGrappleStaff" || itemType == "MadluBoomerang" || IsImbueTool(itemType);
        }

        internal bool IsValidFor(string itemType) {
            if(itemType == "MadluClaws") return state <= 1;
            if(itemType == "MadluFlail") return (state <= 2 || state == 4) && HasValidPose();
            if(itemType == "MadluBoomerang") return state <= 7 && targets != null && targets.Length <= 16 &&
                targets.All(id => id > 0) && targetId >= 0;
            if(IsImbueTool(itemType)) {
                if(state > 3 || !IsFraction(value) || !IsFraction(secondaryValue) ||
                   targets == null || targets.Length > 16 || targets.Length % 2 != 0) return false;
                for(int i = 0; i < targets.Length; i += 2) {
                    if(targets[i] <= 0 || targets[i + 1] < 0 || targets[i + 1] > byte.MaxValue) return false;
                }
                return true;
            }
            if(itemType == "MadluGrappleStaff") return state <= 8 && HasValidPose() &&
                (targetType == ItemHolderType.NONE ? targetId == 0 : targetId > 0 &&
                 (targetType == ItemHolderType.ITEM || targetType == ItemHolderType.CREATURE || targetType == ItemHolderType.PLAYER)) &&
                targetPart != null && targetPart.Length <= 128 && IsFinite(targetOffset);
            return itemType == "MadluChainblade" && state <= 7 &&
                IsFinite(value) && value >= 0f && value <= 1f &&
                IsFinite(secondaryValue) && secondaryValue >= 0f && secondaryValue <= 120f;
        }

        internal static bool IsFinite(float value) {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        internal static bool IsImbueTool(string itemType) {
            return itemType == "SentaraImbueToolFire" || itemType == "SentaraImbueToolGravity" || itemType == "SentaraImbueToolLightning";
        }

        private static bool IsFraction(float value) {
            return IsFinite(value) && value >= 0f && value <= 1f;
        }

        internal static bool IsFinite(Vector3 value) {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private bool HasValidPose() {
            float lengthSquared = rotation.x * rotation.x + rotation.y * rotation.y +
                rotation.z * rotation.z + rotation.w * rotation.w;
            return IsFinite(position) && IsFinite(velocity) && lengthSquared >= 0.98f && lengthSquared <= 1.02f;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.netclient != client) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client) return;
                if(sync.syncData.items.TryGetValue(itemId, out var item) && IsValidFor(item.dataId)) item.madluState = this;
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || !session.items.TryGetValue(itemId, out var item)) return true;
            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId ||
                    !IsValidFor(item.dataId)) return true;
                item.madluState = this;
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
