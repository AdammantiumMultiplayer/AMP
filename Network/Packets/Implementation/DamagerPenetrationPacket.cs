using AMP.Network.Data;
using AMP.Network.Data.Sync;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
	[PacketDefinition((byte)PacketType.DAMAGER_PENETRATION)]
	public class DamagerPenetrationPacket : AMPPacket {
		[SyncedVar] public int itemId;
		[SyncedVar] public int creatureId;
		[SyncedVar] public Vector3 localPoint;
		[SyncedVar] public Vector3 localItemPoint;
		[SyncedVar] public bool penetrated;

		public DamagerPenetrationPacket() { }

		public DamagerPenetrationPacket(int itemId, int creatureId, Vector3 localPoint, Vector3 localItemPoint, bool penetrated) {
			this.itemId = itemId;
			this.creatureId = creatureId;
			this.localPoint = localPoint;
			this.localItemPoint = localItemPoint;
			this.penetrated = penetrated;
		}
		
		public DamagerPenetrationPacket(int itemId, int creatureId, bool penetrated) {
			this.itemId = itemId;
			this.creatureId = creatureId;
			this.penetrated = penetrated;
		}

		public override bool ProcessClient(NetamiteClient client) {
			if(ModManager.clientSync.syncData.items.ContainsKey(itemId)) {
				ItemNetworkData ind = ModManager.clientSync.syncData.items[itemId];

				if(ind.clientsideItem == null) return true;

				CreatureNetworkData cnd = ModManager.clientSync.syncData.creatures[creatureId];
				
				if(penetrated) {
					ind.networkItem.ApplyStabPosition(cnd.creature, localPoint, localItemPoint);
				}
			}
			return true;
		}

		public override bool ProcessServer(NetamiteServer server, ClientData client) {
			if(ModManager.serverInstance.items.ContainsKey(itemId)) {
				server.SendToAllExcept(this, client.ClientId);
			}
			return true;
		}
	}
}
