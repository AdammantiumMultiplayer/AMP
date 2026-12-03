using AMP.GameInteraction;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.MADLU_LIGHTNING)]
    public class MadluLightningPacket : AMPPacket {
        [SyncedVar] public Vector3 position;
        [SyncedVar] public float radius;
        [SyncedVar] public float chargeTime;
        [SyncedVar] public byte cause;

        // StrikeRandom calls StrikeAt, which reports the strike as Script.
        internal const byte Script = 3;

        internal static bool IsReplicatedStrike(byte cause) {
            return cause <= 1 || cause == Script;
        }

        internal bool IsValid() {
            return IsReplicatedStrike(cause) && MadluItemStatePacket.IsFinite(position) &&
                Mathf.Abs(position.x) < 10000f && Mathf.Abs(position.y) < 10000f && Mathf.Abs(position.z) < 10000f &&
                radius > 0f && radius <= 50f && chargeTime >= 0f && chargeTime <= 30f;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync?.madluLightning == null || !IsValid() || ModManager.clientInstance?.netclient != client) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client ||
                   ModManager.clientInstance.allowTransmission != true || !MadluLightningSync.IsMadluLoaded()) return;
                sync.madluLightning.Apply(this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var ampServer = ModManager.serverInstance;
            if(ampServer?.currentLevel == MadluLightningSync.LevelId && client.LoadedLevel &&
                ampServer.crystalHuntRelay.IsSource(client.ClientId) && IsValid()) server.SendToAllExcept(this, client.ClientId);
            return true;
        }
    }
}
