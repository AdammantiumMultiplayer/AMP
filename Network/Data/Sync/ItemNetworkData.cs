using AMP.Data;
using AMP.Datatypes;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using System;
using System.Collections.Generic;
using System.Linq;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Data.Sync {
    public class ItemNetworkData : NetworkData {
        #region Values
        public int networkedId = 0;
        internal string dataId;
        public ItemData.Type category;

        // Clientside Item Id, if 0 we dont own that item
        // Gets asigned when an item is first spawned
        internal int clientsideId = 0;
        public Item clientsideItem;
        private NetworkItem _networkItem;
        internal NetworkItem networkItem {
            get {
                if(clientsideItem == null) return null;
                if(_networkItem == null) _networkItem = clientsideItem.GetComponent<NetworkItem>();
                return _networkItem;
            }
        }

        public Vector3 position;
        public Vector3 rotation;
        internal Vector3 velocity;
        internal Vector3 angularVelocity;

        internal ItemHoldingState[] holdingStates = new ItemHoldingState[0];
        internal string holdingStatesInfo {
            get {
                List<string> states = new List<string>();
                
                if(holdingStates != null) {
                    foreach(ItemHoldingState state in holdingStates) {
                        states.Add(state.ToString());
                    }
                }
                return string.Join(", ", states.ToArray());
            }
        }

        internal float[] axisPosition = new float[0];
        internal float bowPullRatio = 0f; // How far the string is drawn, if it's a bow (NetworkBowString)

        internal long lastBowDrawTimestamp;
        internal bool isMagicProjectile = false;
        internal bool isNpcBowArrow;
        internal long lastNpcShotTimestamp;
        internal NpcArrowShotPacket pendingNpcShot;
        internal float localSpawnTime;
        internal ItemHeldStabPacket heldStab;
        private Queue<ItemActivationPacket> pendingActivations;
        private bool replayingActivations;
        internal ItemPenetrationPacket penetration;
        internal bool meteorImpacted;

        // Value of the item, so the shop gives everyone the same price (see ReadValue / ApplyValue)
        internal float valueOverride = -1;
        internal bool isUsed = false;

        // Item is for sale in the shop (owned by the shopkeeper), see ApplyShopState
        internal bool forSale = false;
        internal bool isSpawning = false;

        internal long lastPositionTimestamp = 0;
        internal bool useFireStaffEffect;
        #endregion

        #region Packet Generation and Reading
        internal void Apply(ItemSpawnPacket p) {
            networkedId  = p.itemId;
            dataId       = p.type;
            category     = (ItemData.Type) p.category;
            clientsideId = p.clientsideId;
            position     = p.position;
            rotation     = p.rotation;
            isMagicProjectile = p.isMagicProjectile;
            isNpcBowArrow = p is NpcArrowSpawnPacket;
            useFireStaffEffect = isMagicProjectile && dataId == "Fire" && p is FireStaffProjectileSpawnPacket;
            valueOverride = p.valueOverride;
            isUsed       = p.isUsed;
            forSale      = p.forSale;
        }

        internal void Apply(ItemPositionPacket p) {
            lock(this) {
                if(p.timestamp < lastPositionTimestamp) return;
                lastPositionTimestamp = p.timestamp;
                position = p.position;
                rotation = p.rotation;
                velocity = p.velocity;
                angularVelocity = p.angularVelocity;
            }
        }

        internal void ApplyNpcShot(NpcArrowShotPacket shot) {
            lastNpcShotTimestamp = shot.timestamp;
            holdingStates = Array.Empty<ItemHoldingState>();
            Apply(shot);
        }

        internal void ApplyPendingNpcShot() {
            var shot = pendingNpcShot;
            if(shot == null || clientsideItem == null || networkItem == null) return;
            pendingNpcShot = null;
            if(clientsideId > 0 || (holdingStates != null && holdingStates.Length > 0)) return;
            UpdateHoldState();
            ApplyPositionToItem();
            if(lastPositionTimestamp == shot.timestamp) networkItem.StartNpcArrowFlight(shot);
        }

        internal void Apply(ItemSnapPacket p) {
            holdingStates   = p.itemHoldingStates;
        }

        internal void Apply(ItemUnsnapPacket p) {
            holdingStates   = new ItemHoldingState[0];
        }

        internal void Apply(ItemSlidePacket p) {
            axisPosition = p.axisPosition;
        }

        internal void Apply(ItemActivationPacket packet) {
            if(!packet.MatchesGrip(holdingStates)) return;
            if(pendingActivations == null) pendingActivations = new Queue<ItemActivationPacket>();
            if(pendingActivations.Count == 16) pendingActivations.Dequeue();
            pendingActivations.Enqueue(packet);
            ReplayPendingActivations();
        }

        internal void ReplayPendingActivations() {
            var pending = pendingActivations;
            if(pending == null || replayingActivations) return;
            replayingActivations = true;
            try {
                while(pending == pendingActivations && pending.Count > 0) {
                    ItemActivationPacket packet = pending.Peek();
                    if(packet.MatchesGrip(holdingStates)) {
                        NetworkItem component = networkItem;
                        if(component == null || !component.TryReplayActivation(packet)) return;
                    }
                    pending.Dequeue();
                }
                if(pending == pendingActivations) pendingActivations = null;
            } finally {
                replayingActivations = false;
            }
        }

        internal void ClearPendingActivations() {
            pendingActivations = null;
        }

        internal void PositionChanged() {
            if(networkItem != null) {
                networkItem.UpdateIfNeeded();
            }
        }

        internal void DespawnLocally() {
            networkItem?.UnregisterEvents();
            Despawn();
        }
        
        internal void Despawn() {
            clientsideItem?.Despawn();
        }

        internal override void ApplyQueuedPosition() {
            ApplyPositionToItem();
        }

        internal void ApplyPositionToItem() {
            if(networkItem == null) return;
            if(holdingStates != null && holdingStates.Length > 0) return;

            networkItem.targetPos = position;
            networkItem.positionVelocity = velocity;
            networkItem.targetRot = Quaternion.Euler(rotation);
            networkItem.rotationVelocity = angularVelocity;
            //clientsideItem.transform.position = position;
            //clientsideItem.transform.eulerAngles = rotation;
            //clientsideItem.rb.velocity = velocity;
            //clientsideItem.rb.angularVelocity = angularVelocity;

            PositionChanged();
        }

        internal void UpdatePositionFromItem() {
            if(clientsideItem == null) return;

            position = clientsideItem.transform.position;
            rotation = clientsideItem.transform.eulerAngles;
            velocity = clientsideItem.physicBody.velocity;
            angularVelocity = clientsideItem.physicBody.angularVelocity;
            
            RecalculateDataTimestamp();
        }

        internal void SetOwnership(bool owner) {
            if(owner) {
                if(clientsideId <= 0) clientsideId = ModManager.clientSync.syncData.currentClientItemId++;
            } else {
                clientsideId = 0;
            }
            networkItem?.UpdateItem();
        }

        internal void UpdateFromHolder() {
            if(clientsideItem == null) return;

            if(clientsideItem.holder != null && clientsideItem.holder.creature != null) {
                ItemHoldingState state = new ItemHoldingState();
                if(SyncFunc.GetCreature(clientsideItem.holder.creature, out state.holderType, out state.holderNetworkId)) {
                    holdingStates = new ItemHoldingState[0];
                    state.equipmentSlot = clientsideItem.holder.drawSlot;
                    holdingStates = new ItemHoldingState[] { state };
                    return; // Just exit, no need to do more checks if the item is snapped somewhere on a creature
                }

                if(clientsideItem.holder.parentItem != null) {
                    NetworkItem ni = clientsideItem.holder.parentItem.GetComponent<NetworkItem>();
                    if(ni != null) {
                        holdingStates = new ItemHoldingState[] {
                            new ItemHoldingState(ni.itemNetworkData.networkedId, 0, Side.Right, ItemHolderType.ITEM)
                        };
                        
                        return; // Just exit, no need to do more checks if the item is snapped somewhere on another item
                    }
                }

                if(WorldHolders.IsWorldHolder(clientsideItem.holder)) {
                    holdingStates = new ItemHoldingState[] {
                        new ItemHoldingState(WorldHolders.GetId(clientsideItem.holder), Holder.DrawSlot.None, ItemHolderType.WORLD)
                    };
                    axisPosition = new float[0];
                    return; // Snapped to a rack / statue in the level
                }
            }

            List<ItemHoldingState> states = new List<ItemHoldingState>();
            List<float> axisPos = new List<float>();
            byte counter = 1;
            foreach(Handle handle in clientsideItem.handles) {
                foreach(RagdollHand ragdollHand in handle.handlers) {
                    ItemHoldingState itemHoldingState = new ItemHoldingState();
                    if(SyncFunc.GetCreature(ragdollHand.creature, out itemHoldingState.holderType, out itemHoldingState.holderNetworkId)) {
                        itemHoldingState.holdingIndex = counter;
                        itemHoldingState.holdingSide = ragdollHand.side;
                        if(ragdollHand.gripInfo != null) {
                            axisPos.Add(ragdollHand.gripInfo.axisPosition);
                            int index = handle.orientations.IndexOf(ragdollHand.gripInfo.orientation);
                            if(index != -1) {
                                itemHoldingState.orientationIndex = (byte) index;
                            }
                        } else {
                            axisPos.Add(0);
                            itemHoldingState.orientationIndex = 0;
                        }
                        states.Add(itemHoldingState);
                        // Continue, so dual weilding might finally work properly
                    }
                }
                counter++;
            }

            holdingStates = states.ToArray();
            axisPosition = axisPos.ToArray();

            // If there are no states, just set all values to none
            if(states.Count == 0) {
                axisPosition = new float[0];
            }
        }

        internal void UpdateSlidePos() {
            int cnt = 0;
            foreach(Handle handle in clientsideItem?.handles) {
                if(cnt >= axisPosition.Length) return;

                if(handle.handlers.Count > 0) {
                    if(handle.handlers[0].gripInfo != null) {
                        handle.handlers[0].gripInfo.axisPosition = axisPosition[cnt];
                        handle.UpdateHandle(handle.handlers[0]);
                    }
                    cnt++;
                }
            }
        }

        /// <param name="startingSync">The item just started getting synced (spawned from the server or matched with a map default item).
        /// It doesn't get taken out of a holder in the level then, the server might not know yet that it sits in a rack.
        /// If it should go into a rack that is full already, it is a duplicate and gets despawned.</param>
        internal void UpdateHoldState(bool startingSync = false) {
            if(clientsideItem == null) return;
            networkItem?.CheckActivationGrip();

            if(holdingStates == null || holdingStates.Length == 0) {
                if(clientsideItem.holder != null && !(startingSync && WorldHolders.IsWorldHolder(clientsideItem.holder)))
                    clientsideItem.holder.UnSnap(clientsideItem);

                if(clientsideItem.mainHandler != null) {
                    clientsideItem.mainHandler.UnGrab(false);
                    
                    if(clientsideItem?.mainHandler?.handles != null) {
                        foreach(HandleRagdoll hr in clientsideItem.mainHandler.handles) {
                            hr.Release();
                        }
                    }
                }

                foreach(Handle handle in clientsideItem.handles) {
                    handle.Release();
                }

                clientsideItem.ResetRagdollCollision();
            } else {
                ReleaseStaleGrips();
                ItemHoldingState worldState = holdingStates.FirstOrDefault(s => s != null && s.holderType == ItemHolderType.WORLD);
                if(worldState != null) {
                    SnapToWorldHolder(worldState.holderNetworkId, startingSync);
                    return;
                }

                // Held or snapped by something else now, take it out of the rack it was in
                if(WorldHolders.IsWorldHolder(clientsideItem.holder)) {
                    clientsideItem.holder.UnSnap(clientsideItem);
                }

                // Check that all hands that grab are registered as grabbing
                int index = 0;
                foreach(Handle handle in clientsideItem.handles) {
                    bool isHeld = holdingStates.Where(s => s.holdingIndex == index).ToArray().Length > 0;

                    if(!isHeld) {
                        handle?.Release();
                    }

                    index++;
                }

                // Check that all hands that should grab are grabbing
                foreach(ItemHoldingState holdingState in holdingStates) {
                    if(holdingState == null) continue;
                    if(holdingState.holderType == ItemHolderType.ITEM) {
                        if(ModManager.clientSync.syncData.items.ContainsKey(holdingState.holderNetworkId)) {
                            ItemNetworkData ind = ModManager.clientSync.syncData.items[holdingState.holderNetworkId];
                            if(ind.clientsideItem == null) return;
                            if(ind.clientsideItem.childHolders.Count <= 0) return;

                            ind.clientsideItem.childHolders[0].Snap(clientsideItem);

                            Log.Debug(Defines.CLIENT, $"Put item {dataId} into {ind.dataId}.");

                            // TODO: Probably return? Needs more testing
                        }
                    } else {
                        Creature creature = null;
                        string name = "";
                        switch(holdingState.holderType) {
                            case ItemHolderType.PLAYER:
                                if(ModManager.clientSync.syncData.players.ContainsKey(holdingState.holderNetworkId)) {
                                    PlayerNetworkData ps = ModManager.clientSync.syncData.players[holdingState.holderNetworkId];
                                    creature = ps.creature;
                                    name = "player " + ps.name;
                                }
                                break;
                            case ItemHolderType.CREATURE:
                                if(ModManager.clientSync.syncData.creatures.ContainsKey(holdingState.holderNetworkId)) {
                                    CreatureNetworkData cs = ModManager.clientSync.syncData.creatures[holdingState.holderNetworkId];
                                    creature = cs.creature;
                                    name = "creature " + cs.creatureType;
                                }
                                break;
                            default: break;
                        }

                        if(holdingState.holderType == ItemHolderType.NONE) return;
                        if(creature == null) return;

                        if(holdingState.equipmentSlot == Holder.DrawSlot.None) {
                            ApplyGrip(holdingState, creature.GetHand(holdingState.holdingSide));
                            Log.Debug(Defines.CLIENT, $"Grabbed item {dataId} by {name} with hand {holdingState.holdingSide}.");
                        } else { // its in a equipment slot
                                 // Brute Force all other items to be unsnapped - Hopefully this finally fixes it
                            Holder h = creature.equipment.GetHolder(holdingState.equipmentSlot);
                            foreach(Item item in Item.allActive) {
                                if(item.holder == h) {
                                    creature.equipment.GetHolder(holdingState.equipmentSlot).UnSnap(item);
                                }
                            }

                            creature.equipment.GetHolder(holdingState.equipmentSlot).Snap(clientsideItem);

                            Log.Debug(Defines.CLIENT, $"Snapped item {dataId} to {name} with slot {holdingState.equipmentSlot}.");
                        }
                        creature.RefreshCollisionOfGrabbedItems();
                    }
                }
            }
            ReplayPendingActivations();
        }

        private void ReleaseStaleGrips() {
            for(int index = 0; index < clientsideItem.handles.Count; index++) {
                Handle handle = clientsideItem.handles[index];
                if(handle == null) continue;

                for(int i = handle.handlers.Count - 1; i >= 0; i--) {
                    RagdollHand hand = handle.handlers[i];
                    if(hand == null || hand.grabbedHandle != handle) continue;

                    bool keepGrip = holdingStates.Any(state => state != null && state.holdingIndex == index + 1 &&
                        state.equipmentSlot == Holder.DrawSlot.None && state.holdingSide == hand.side &&
                        SyncFunc.GetCreature(state.holderType, state.holderNetworkId, includePlayer: true)?.GetHand(state.holdingSide) == hand);
                    if(!keepGrip) hand.UnGrab(false);
                }
            }
        }

        private void ApplyGrip(ItemHoldingState state, RagdollHand hand) {
            int index = state.holdingIndex - 1;
            if(hand == null || index < 0 || index >= clientsideItem.handles.Count) return;
            Handle handle = clientsideItem.handles[index];
            if(handle == null) return;

            HandlePose pose = state.orientationIndex < handle.orientations.Count ? handle.orientations[state.orientationIndex] : null;
            bool alreadyHolding = hand.grabbedHandle == handle;
            if(alreadyHolding && (pose == null || hand.gripInfo?.orientation == pose)) return;
            float axisPosition = alreadyHolding ? hand.gripInfo?.axisPosition ?? 0f : 0f;

            try {
                if(hand.grabbedHandle != null) hand.UnGrab(false);
                if(pose != null) hand.Grab(handle, pose, axisPosition);
                else hand.Grab(handle);
                clientsideItem.IgnoreRagdollCollision(hand.ragdoll);
            } catch(Exception e) {
                Log.Err(e);
            }
        }
        #endregion

        #region Imbues
        internal bool isApplyingImbue { get; private set; }

        internal void Apply(ItemImbuePacket p) {
            if(clientsideItem == null || p.index >= clientsideItem.imbues.Count || float.IsNaN(p.amount)) return;
            Imbue imbue = clientsideItem.imbues[p.index];
            if(imbue == null) return;

            isApplyingImbue = true;
            try {
                if(p.amount > 0f && (imbue.spellCastBase == null || imbue.spellCastBase.id != p.type)) {
                    SpellCastCharge spell = Catalog.GetData<SpellCastCharge>(p.type, false);
                    if(spell == null) {
                        Log.Err(Defines.CLIENT, $"Couldn't find imbue spell {p.type}.");
                        return;
                    }

                    if(imbue.spellCastBase != null) imbue.UnloadCurrentSpell();
                    imbue.Transfer(spell, p.amount);
                    if(imbue.spellCastBase == null) return;
                }

                if(imbue.energy != p.amount || (p.amount <= 0f && imbue.spellCastBase != null)) {
                    imbue.SetEnergyInstant(p.amount);
                }
            } finally {
                isApplyingImbue = false;
            }
        }
        #endregion

        private void SnapToWorldHolder(int holderId, bool startingSync) {
            Holder holder = WorldHolders.Find(holderId, clientsideItem.transform.position);
            if(holder == null) {
                Log.Warn(Defines.CLIENT, $"Couldn't find the holder {holderId} to put item {dataId} ({networkedId}) into.");
                return;
            }
            if(clientsideItem.holder == holder) return; // Already in there (map default items)

            // Items in there that aren't synced (yet) are local copies of the level, the synced item replaces them
            foreach(Item occupant in holder.items.ToArray()) {
                if(occupant == null || occupant == clientsideItem) continue;
                if(IsSyncedOrPending(occupant)) continue;

                Log.Debug(Defines.CLIENT, $"Despawning unsynced item {occupant.data?.id} in holder {holder.name}, the synced item {dataId} ({networkedId}) goes there.");
                holder.UnSnap(occupant, true);
                occupant.Despawn();
            }

            if(!holder.HasSlotFree()) {
                if(startingSync) {
                    // Spawned into a rack that already has a synced item in it, the same item got spawned twice
                    Log.Debug(Defines.CLIENT, $"Holder {holder.name} is already full, despawning the duplicate item {dataId} ({networkedId}).");
                    DespawnDuplicate();
                } else {
                    Log.Warn(Defines.CLIENT, $"Holder {holder.name} is full, couldn't put item {dataId} ({networkedId}) into it.");
                }
                return;
            }

            // Let go of it first, the holder doesn't take items that are still held
            if(clientsideItem.holder != null) clientsideItem.holder.UnSnap(clientsideItem);
            foreach(Handle handle in clientsideItem.handles) {
                handle.Release();
            }

            holder.Snap(clientsideItem);
            Log.Debug(Defines.CLIENT, $"Put item {dataId} ({networkedId}) into holder {holder.name}.");
        }

        /// <summary>
        /// Reads what the shop calculates the price from: the value the item has on its own (stock of a shop, rewards) and if it is used
        /// </summary>
        internal void ReadValue() {
            if(clientsideItem == null) return;

            ContentCustomDataValueOverride valueData;
            valueOverride = clientsideItem.TryGetCustomData(out valueData) && valueData != null ? valueData.value : -1;
            isUsed = clientsideItem.isUsed;
            forSale = clientsideItem.owner == Item.Owner.Shopkeeper;
        }

        /// <summary>
        /// Gives our copy of the item the value of the original, otherwise every player gets a different price for it
        /// </summary>
        internal void ApplyValue() {
            if(clientsideItem == null) return;

            if(valueOverride >= 0) clientsideItem.SetValue(valueOverride);
            clientsideItem.isUsed = isUsed;
        }

        internal bool applyingShopState = false;

        /// <summary>
        /// Puts the item up for sale (shopkeeper owns it, price tag) or takes it out of the shop, like the synced state says.
        /// Items owned by the shopkeeper get stored into the shop stock of the save when leaving the level, so every player ends up with the same stock.
        /// </summary>
        internal void ApplyShopState() {
            if(clientsideItem == null) return;

            applyingShopState = true;
            try {
                if(forSale) {
                    if(clientsideItem.owner != Item.Owner.Shopkeeper) clientsideItem.SetOwner(Item.Owner.Shopkeeper);
                    if(Shop.local != null && clientsideItem.GetComponentInChildren<ShopPriceTag>(true) == null) {
                        Shop.local.AddPriceTags(clientsideItem);
                    }
                } else {
                    if(clientsideItem.owner == Item.Owner.Shopkeeper) {
                        clientsideItem.SetOwner(Item.Owner.Player);
                        if(Shop.local != null) Shop.local.RemovePriceTags(clientsideItem);
                    }
                }
            } catch(Exception e) {
                Log.Err(Defines.CLIENT, $"Couldn't apply the shop state of item {dataId} ({networkedId}): {e}");
            } finally {
                applyingShopState = false;
            }
        }

        // Synced, or sent to the server and waiting for its network id
        private static bool IsSyncedOrPending(Item item) {
            NetworkItem ni = item.GetComponent<NetworkItem>();
            if(ni != null && ni.itemNetworkData != null && ni.itemNetworkData.networkedId > 0) return true;
            return ModManager.clientSync.syncData.items.Values.Any(ind => ind != null && ind.clientsideItem == item);
        }

        /// <summary>
        /// Removes the item for everyone, used for items that got spawned twice
        /// </summary>
        private void DespawnDuplicate() {
            if(networkedId > 0) {
                new ItemDespawnPacket(this).SendToServerReliable();
                ModManager.clientSync.syncData.items.TryRemove(networkedId, out _);
            }

            NetworkItem ni = networkItem;
            if(ni != null) {
                ni.UnregisterEvents(); // The despawn event would send it again
                UnityEngine.Object.Destroy(ni); // Items get pooled, it must not stay on the item
            }
            networkedId = 0;

            Despawn();
        }

        #region Check Functions
        internal bool AllowSyncGrabEvent() {
            if(networkedId < 0) return false;
            if(clientsideId < 0) return false;
            if(clientsideItem == null) return false;

            if(clientsideItem.GetComponentInParent<NetworkPlayerCreature>() != null) return false; // Custom creature is another player

            ItemHolderType holderType = ItemHolderType.NONE;
            int holderNetworkId = 0;
            if(holdingStates.Length > 0) {
                holderType = holdingStates[0].holderType;
                holderNetworkId = holdingStates[0].holderNetworkId;
            }

            return holderType == ItemHolderType.PLAYER || !(ModManager.clientSync.syncData.creatures.ContainsKey(holderNetworkId) && ModManager.clientSync.syncData.creatures[holderNetworkId].clientsideId <= 0);
        }
        #endregion
    }
}