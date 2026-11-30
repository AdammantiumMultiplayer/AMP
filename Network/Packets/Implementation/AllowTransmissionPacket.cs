using AMP.Data;
using AMP.Logging;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ALLOW_TRANSMISSION)]
    public class AllowTransmissionPacket : AMPPacket {
        [SyncedVar] public bool allow;

        public AllowTransmissionPacket() { }

        public AllowTransmissionPacket(bool allow) {
            this.allow = allow;
        }

        public override bool ProcessClient(NetamiteClient client) {
            Dispatcher.Enqueue(() => {
                var activeClient = ModManager.clientInstance;
                if(client == null || !client.IsConnected || activeClient?.netclient != client) return;

                if(!activeClient.allowTransmission && allow && activeClient.clearedItems) {
                    ModManager.clientSync.CleanCollidingItems();
                }

                activeClient.allowTransmission = allow;
                Log.Debug(Defines.CLIENT, $"Transmission is now {(allow ? "en" : "dis")}abled");
            });

            return true;
        }
    }
}
