using AMP.Data;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using System;
using System.Linq;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.CLEAR_DATA)]
    public class ClearPacket : AMPPacket {
        [SyncedVar] public bool clearItems = true;
        [SyncedVar] public bool clearCreatures = true;
        [SyncedVar] public bool serverHasItems = false; // The server sends its item list right after, see Config.DESPAWN_LOCAL_ITEMS_ON_LEVEL_LOAD

        public ClearPacket() { }

        public ClearPacket(bool clearItems, bool clearCreatures, bool serverHasItems = false) {
            this.clearItems = clearItems;
            this.clearCreatures = clearCreatures;
            this.serverHasItems = serverHasItems;
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(ModManager.clientSync == null) return true;
            if(ModManager.clientSync.syncData == null) return true;

            if(clearCreatures) {
                foreach(CreatureNetworkData cnd in ModManager.clientSync.syncData.creatures.Values.ToList()) {
                    if(cnd == null) continue;
                    if(cnd.creature == null) continue;

                    try {
                        Dispatcher.Enqueue(() => {
                            cnd?.creature?.Despawn();
                        });
                    } catch(Exception e) {
                        Log.Err(e);
                    }
                    ClientSync.PrintAreaStuff("Creature 3");
                }
                lock(ModManager.clientSync.syncData.creatures) {
                    ModManager.clientSync.syncData.creatures.Clear();
                }
            }
            if(clearItems) {
                foreach(ItemNetworkData ind in ModManager.clientSync.syncData.items.Values.ToList()) {
                    if(ind == null) continue;
                    if(ind.clientsideItem == null) continue;

                    try {
                        Dispatcher.Enqueue(() => {
                            ind?.clientsideItem?.Despawn();
                        });
                    } catch(Exception e) {
                        Log.Err(e);
                    }

                    ClientSync.PrintAreaStuff("Item 2");
                }
                lock(ModManager.clientSync.syncData.items) {
                    ModManager.clientSync.syncData.items.Clear();
                }
                ModManager.clientInstance.clearedItems = true;

                ModManager.clientInstance.levelItemsFromServer = serverHasItems;
                if(serverHasItems && Config.DESPAWN_LOCAL_ITEMS_ON_LEVEL_LOAD) {
                    // Queued before the item spawn packets of the server get processed, so none of the level items get matched with them
                    Dispatcher.Enqueue(() => {
                        ModManager.clientSync.DespawnLocalLevelItems();
                    });
                }
            }

            return true;
        }
    }
}
