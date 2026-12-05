using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.DALGARIAN_DOOR_STATE)]
    public class DalgarianDoorStatePacket : AMPPacket {
        internal const int MaxIdLength = 512;

        [SyncedVar] public int seed;
        [SyncedVar] public string doorId;
        [SyncedVar] public bool open;

        internal bool HasValidId => !string.IsNullOrEmpty(doorId) && doorId.Length <= MaxIdLength;

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.netclient != client || !HasValidId) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync == sync && ModManager.clientInstance?.netclient == client)
                    sync.dalgarianDoors.Receive(this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(HasValidId) ModManager.serverInstance?.UpdateDalgarianDoor(this);
            return true;
        }
    }
}

