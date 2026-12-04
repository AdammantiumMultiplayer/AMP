using AMP.Data;
using AMP.Events;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Network.Helper;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.ITEM_SPAWN)]
    public class ItemSpawnPacket : AMPPacket {
        [SyncedVar]       public int     itemId;
        [SyncedVar]       public string  type;
        [SyncedVar]       public byte    category;
        [SyncedVar]       public int     clientsideId;
        [SyncedVar]       public Vector3 position;
        [SyncedVar(true)] public Vector3 rotation;
        [SyncedVar]       public bool    isMagicProjectile;
        [SyncedVar]       public float   valueOverride = -1; // Price of the item if it has its own (shop stock, rewards), -1 if it uses the default of its data
        [SyncedVar]       public bool    isUsed;             // Used items are worth less in the shop
        [SyncedVar]       public bool    forSale;            // Belongs to the shopkeeper (shop stock), gets a price tag

        public ItemSpawnPacket() { }

        public ItemSpawnPacket(int itemId, string type, byte category, int clientsideId, Vector3 position, Vector3 rotation, bool isMagicProjectile) {
            this.itemId       = itemId;
            this.type         = type;
            this.category     = category;
            this.clientsideId = clientsideId;
            this.position     = position;
            this.rotation     = rotation;
            this.isMagicProjectile = isMagicProjectile;
        }

        public ItemSpawnPacket(ItemNetworkData ind)
            : this(ind, ind.clientsideItem?.GetComponentInChildren<ItemMagicProjectile>(true)) { }

        internal ItemSpawnPacket(ItemNetworkData ind, ItemMagicProjectile projectile)
            : this( itemId:       ind.networkedId
                  , type:         ind.dataId
                  , category:     (byte) ind.category
                  , clientsideId: ind.clientsideId
                  , position:     ind.position
                  , rotation:     ind.rotation
                  , isMagicProjectile: ind.isMagicProjectile
                  ) {
            this.valueOverride = ind.valueOverride;
            this.isUsed        = ind.isUsed;
            this.forSale       = ind.forSale;

            if(projectile != null) {
                if(projectile.imbueSpellCastCharge != null) {
                    SpellData spellData = projectile.imbueSpellCastCharge;
                    this.type = spellData.id;
                }
                this.isMagicProjectile = true;
            }
        }

        internal static bool UsesFireStaffEffect(ItemMagicProjectile projectile) {
            if(projectile == null || !(projectile.imbueSpellCastCharge is SpellCastProjectile spell) || spell.id != "Fire") return false;

            string effectId = projectile.effectInstance?.effectData?.id;
            return !string.IsNullOrEmpty(effectId) && effectId == spell.imbueHitProjectileEffectData?.id &&
                   effectId != spell.imbueUseProjectileEffectData?.id;
        }

        internal static ItemSpawnPacket Create(ItemNetworkData ind, ItemMagicProjectile projectile = null) {
            if(ind.useFireStaffEffect) return new FireStaffProjectileSpawnPacket(ind, projectile);
            if(ind.npcSpellCasterId > 0) return new NpcSpellProjectileSpawnPacket(ind);
            return new ItemSpawnPacket(ind, projectile);
        }

        public override bool ProcessClient(NetamiteClient client) {
            // Older clients can still register a blank crystal on the server.
            if(category == (byte) ItemData.Type.Crystal) return true;

            bool already_existed_on_server = false;
            if(clientsideId < 0) {
                already_existed_on_server = true;
                clientsideId = Math.Abs(clientsideId);
            }

            if(ModManager.clientSync.syncData.items.ContainsKey(-clientsideId)) { // Item has been spawned by player
                ItemNetworkData exisitingSync = ModManager.clientSync.syncData.items[-clientsideId];
                exisitingSync.networkedId = itemId;

                ModManager.clientSync.syncData.items.TryRemove(-clientsideId, out _);

                if(ModManager.clientSync.syncData.items.ContainsKey(itemId)) { // Item with that networking id is already spawned on the client, so no need to double it
                    if(ModManager.clientSync.syncData.items[itemId] != exisitingSync) {
                        Dispatcher.Enqueue(() => {
                            if(exisitingSync.clientsideItem == null) return;
                            if(exisitingSync.clientsideItem.isBrokenPiece) return;
                            if(exisitingSync.isSpawning) return;
                            if(exisitingSync.clientsideItem.IsHanded()) return;

                            exisitingSync.clientsideItem.Despawn();
                            ClientSync.PrintAreaStuff("Item 4");
                        });
                    } else {
                        Dispatcher.Enqueue(() => {
                            exisitingSync.ApplyPositionToItem();
                        });
                    }
                    return true;
                } else { // Assign item to its network Id
                    ModManager.clientSync.syncData.items.TryAdd(itemId, exisitingSync);
                }

                if(already_existed_on_server) { // Server told us he already knows about the item, so we unset the clientsideId to make sure we dont send unnessasary position updates
                    Log.Debug(Defines.CLIENT, $"Server knew about item {type} (Local: {exisitingSync.clientsideId} - Server: {itemId}) already (Probably map default item).");
                    exisitingSync.clientsideId = 0; // Server had the item already known, so reset that its been spawned by the player
                }

                ClientSync sync = ModManager.clientSync;
                Dispatcher.Enqueue(() => {
                    if(exisitingSync.isMagicProjectile) {
                        if(ModManager.clientSync != sync) return;

                        Item item = exisitingSync.clientsideItem;
                        if(item == null || item.spawnTime != exisitingSync.localSpawnTime || !item.isActiveAndEnabled) {
                            if(sync.syncData.items.TryRemove(itemId, out _)) new ItemDespawnPacket(itemId).SendToServerReliable();
                            return;
                        }
                    }
                    exisitingSync.StartNetworking();
                });
            } else { // Item has been spawned by other player or already existed in session
                if(ModManager.clientSync.syncData.items.ContainsKey(itemId)) {
                    //Spawner.TrySpawnItem(ModManager.clientSync.syncData.items[itemSpawnPacket.itemId]);
                    return true;
                }

                ItemNetworkData ind = new ItemNetworkData();
                ind.Apply(this);

                ClientSync sync = ModManager.clientSync;
                // A despawn can arrive before the main thread handles the spawn.
                if(ind.isMagicProjectile && !sync.syncData.items.TryAdd(ind.networkedId, ind)) return true;
                Dispatcher.Enqueue(() => {
                    if(ModManager.clientSync != sync) return;
                    if(ind.isMagicProjectile) {
                        if(sync.syncData.items.TryGetValue(ind.networkedId, out ItemNetworkData current) && current == ind) {
                            Spawner.TrySpawnItem(ind);
                        }
                        return;
                    }

                    ThunderRoad.Item item_found = SyncFunc.DoesItemAlreadyExist(ind, ThunderRoad.Item.allActive);

                    if(item_found == null) {
                        Spawner.TrySpawnItem(ind);
                    } else {
                        ind.clientsideItem = item_found;
                        //item_found.disallowDespawn = true;

                        Log.Debug(Defines.CLIENT, $"Item {ind.dataId} ({ind.networkedId}) matched with server.");

                        ind.StartNetworking();
                    }
                    sync.syncData.items.TryAdd(ind.networkedId, ind);
                });
            }
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            ItemNetworkData ind = new ItemNetworkData();
            ind.Apply(this);
            if(ind.npcSpellCasterId > 0 && (!ind.isMagicProjectile || !NpcSpellCastPacket.IsFinite(ind.npcSpellProjectileImpulse) ||
               !ModManager.serverInstance.creature_owner.TryGetValue(ind.npcSpellCasterId, out int casterOwner) ||
               casterOwner != client.ClientId)) {
                // The projectile can finish spawning after its NPC changes owners.
                ind.npcSpellCasterId = 0;
            }

            //Log.Debug($"{itemId}  {type}  {category}");

            ItemNetworkData found = SyncFunc.DoesItemAlreadyExist(ind, ModManager.serverInstance.items);
            if(found != null) ind.networkedId = found.networkedId;

            bool was_duplicate = false;
            if(ind.networkedId <= 0) {
                ind.networkedId = ModManager.serverInstance.NextItemId;
                ModManager.serverInstance.items.TryAdd(ind.networkedId, ind);
                ModManager.serverInstance.UpdateItemOwner(ind, client);
                Log.Debug(Defines.SERVER, $"{client.ClientName} has spawned item {ind.dataId} ({ind.networkedId})");
            } else {
                ind.clientsideId = -ind.clientsideId;
                Log.Debug(Defines.SERVER, $"{client.ClientName} has duplicate of {ind.dataId} ({ind.networkedId})");
                was_duplicate = true;
            }

            server.SendTo(client, Create(ind));

            if(was_duplicate) return true; // If it was a duplicate, dont send it to other players

            ind.clientsideId = 0;

            server.SendToAllExcept(Create(ind), client.ClientId);

            ServerEvents.InvokeOnItemSpawned(ind, client);

            Cleanup.CheckItemLimit(client);
            return true;
        }
    }
}
