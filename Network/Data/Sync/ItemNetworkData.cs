using AMP.Data;
using AMP.Datatypes;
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

        internal bool isMagicProjectile = false;
        internal float localSpawnTime;
        internal ItemHeldStabPacket heldStab;
        private Queue<ItemActivationPacket> pendingActivations;
        private bool replayingActivations;
        internal ItemPenetrationPacket penetration;
        internal bool meteorImpacted;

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
            useFireStaffEffect = isMagicProjectile && dataId == "Fire" && p is FireStaffProjectileSpawnPacket;
        }

        internal void Apply(ItemPositionPacket p) {
            if(p.timestamp < lastPositionTimestamp) return;

            lastPositionTimestamp = p.timestamp;

            position        = p.position;
            rotation        = p.rotation;
            velocity        = p.velocity;
            angularVelocity = p.angularVelocity;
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

        internal void UpdateHoldState() {
            if(clientsideItem == null) return;
            networkItem?.CheckActivationGrip();

            if(holdingStates == null || holdingStates.Length == 0) {
                if(clientsideItem.holder != null)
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
