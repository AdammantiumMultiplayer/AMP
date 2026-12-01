using AMP.Datatypes;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_ACTIVATION)]
    public class ItemActivationPacket : AMPPacket {
        [SyncedVar] public int itemId;
        [SyncedVar] public int playerId;
        [SyncedVar] public byte handleIndex;
        [SyncedVar] public Side side;
        [SyncedVar] public Interactable.Action action;
        [SyncedVar] public bool replayAction;
        [SyncedVar] public bool updateInferno;
        [SyncedVar] public uint infernoMask;

        internal static bool IsUseAction(Interactable.Action action) {
            return action == Interactable.Action.UseStart || action == Interactable.Action.UseStop ||
                   action == Interactable.Action.AlternateUseStart || action == Interactable.Action.AlternateUseStop;
        }

        internal bool MatchesGrip(ItemHoldingState[] states) {
            if(handleIndex == 0 || (side != Side.Left && side != Side.Right) || states == null) return false;
            foreach(ItemHoldingState state in states) {
                if(state != null && state.holderType == ItemHolderType.PLAYER && state.holderNetworkId == playerId &&
                   state.equipmentSlot == Holder.DrawSlot.None && state.holdingIndex == handleIndex && state.holdingSide == side) return true;
            }
            return false;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null || client == null || playerId == client.ClientId || !IsUseAction(action)) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || ModManager.clientInstance?.netclient != client || !client.IsConnected ||
                   !ModManager.clientInstance.allowTransmission) return;
                if(sync.syncData.items.TryGetValue(itemId, out var item)) item.Apply(this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(itemId <= 0 || !IsUseAction(action) || (!replayAction && !updateInferno) ||
               session == null || !session.items.TryGetValue(itemId, out var item)) return true;
            lock(item) {
                if(!session.item_owner.TryGetValue(itemId, out int owner) || owner != client.ClientId) return true;
                playerId = client.ClientId;
                if(MatchesGrip(item.holdingStates)) server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
