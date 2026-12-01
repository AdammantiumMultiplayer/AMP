using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents.Parts;
using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using AMP.Network.Helper;
using Netamite.Helper;
using System;
using ThunderRoad;
using ThunderRoad.Skill.SpellPower;
using UnityEngine;

namespace AMP.Network.Client.NetworkComponents {
    internal partial class NetworkItem : NetworkPositionRotation {
        protected Item item;
        internal ItemNetworkData itemNetworkData;
        
        private bool isKinematicItem = false;
        private ItemPenetrationPacket sentPenetration;
        private Ragdoll embeddedRagdoll;
        private bool wasKinematicBeforeEmbedding;
        
        internal void Init(ItemNetworkData itemNetworkData) {
            CaptureKinematicState(); // Before SetOwnership below, UpdateItem makes items of others kinematic
            if(this.itemNetworkData != itemNetworkData) registeredEvents = false;
            this.itemNetworkData = itemNetworkData;
            
            targetPos = itemNetworkData.position;
            targetRot = Quaternion.Euler(itemNetworkData.rotation);
            
            if(ModManager.clientSync.syncData.owningItems.Contains(itemNetworkData.networkedId) != IsSending()) {
                itemNetworkData.SetOwnership(ModManager.clientSync.syncData.owningItems.Contains(itemNetworkData.networkedId));
            }
            
            bodyToUpdate = item?.physicBody?.rigidBody;

            // Bows sync how far they are drawn
            if(item != null && item.GetComponentInChildren<BowString>() != null) gameObject.GetElseAddComponent<NetworkBowString>();
            
            RegisterEvents();
        }
        
        protected void Awake() {
            OnAwake();
        }
        
        protected void OnAwake() {
            item = GetComponent<Item>();
        }
        
        protected void Start() {
            CaptureKinematicState();
        }
        
        // Init runs right after the component got added, before Start. Reading it in Start picked up the kinematic state
        // UpdateItem sets for items of other players, so the item stayed frozen even after taking it over.
        private bool kinematicCaptured = false;
        private void CaptureKinematicState() {
            if(kinematicCaptured) return;
            if(item == null || item.physicBody == null) return;
            
            isKinematicItem = item.physicBody.isKinematic;
            if(item.holder != null || item.isGripped || item.handlers?.Count > 0) {
                isKinematicItem = false;
            }
            kinematicCaptured = true;
        }
        
        internal override bool IsSending() {
            return itemNetworkData != null && itemNetworkData.clientsideId > 0;
        }
        
        internal int lastTime = 0;
        public override void ManagedUpdate() {
            UpdateHeldStab();
            UpdateActivation();
            try {
                if (IsSending() || itemNetworkData.holdingStates == null || itemNetworkData.holdingStates.Length > 0 ||
                    (embeddedRagdoll != null && item?.mainHandler != null)) {
                    ClearEmbeddedCollision();
                    UpdateHeldStab();
                    return;
                }
                if (transform == null) return;
            }catch(NullReferenceException) {
                return;
            }
            UpdateHeldStab();
            if(ApplyEmbeddedPose()) return;
            if(ClearEmbeddedCollision()) UpdateItem();
            
            if(itemNetworkData.lastPositionTimestamp >= NetworkData.GetDataTimestamp() - Config.NET_COMP_DISABLE_DELAY) {
                if(lastTime > 0) UpdateItem();
                lastTime = 0;
                
                try {
                    if(item.renderers.Count > 0 && !item.IsVisible()) {
                        transform.position = targetPos;
                        transform.rotation = targetRot;
                    } else {
                        base.ManagedUpdate();
                    }
                }catch(NullReferenceException) {
                    base.ManagedUpdate();
                }
            } else if(lastTime != (int) Time.time) {
                if(lastTime == 0) UpdateItem();
                lastTime = (int) Time.time;
                
                foreach(Renderer renderer in item.renderers) {
                    if(renderer == null) continue;
                    if(!renderer.isVisible) return;
                }
                
                if(bodyToUpdate) {
                    bodyToUpdate.rotation = targetRot;
                    bodyToUpdate.position = targetPos;
                } else {
                    transform.rotation = targetRot;
                    transform.position = targetPos;
                }
            }
        }

        internal bool SendPenetration() {
            RagdollPart part = FindEmbeddedPart();
            if(part != null && SyncFunc.GetCreature(part.ragdoll?.creature, out var type, out int id) &&
               type == Datatypes.ItemHolderType.CREATURE && id > 0) {
                Transform parent = part.transform;
                Vector3 position = parent.InverseTransformPoint(item.transform.position);
                Quaternion rotation = Quaternion.Inverse(parent.rotation) * item.transform.rotation;
                string partName = part.name;
                if(sentPenetration != null && sentPenetration.creatureId == id && sentPenetration.partName == partName &&
                   (sentPenetration.position - position).sqrMagnitude < 0.0001f &&
                   Quaternion.Angle(sentPenetration.rotation, rotation) < Config.REQUIRED_ROTATION_DISTANCE) return false;

                sentPenetration = new ItemPenetrationPacket(itemNetworkData.networkedId, id, partName, position, rotation);
                sentPenetration.SendToServerReliable();
                return true;
            }

            if(sentPenetration == null) return false;
            sentPenetration = null;
            new ItemPenetrationPacket(itemNetworkData.networkedId).SendToServerReliable();
            return true;
        }

        private RagdollPart FindEmbeddedPart() {
            if(item == null || !item.isPenetrating || item.holder != null || item.mainHandler != null || item.isTelekinesisGrabbed) return null;

            foreach(CollisionHandler handler in item.collisionHandlers) {
                if(handler == null || handler.collisions == null) continue;
                foreach(CollisionInstance collision in handler.collisions) {
                    if(collision != null && collision.damageStruct.damageType == DamageType.Pierce &&
                       !collision.damageStruct.penetrationFromThrow &&
                       collision.damageStruct.penetration != DamageStruct.Penetration.None &&
                       collision.damageStruct.penetrationJoint != null && collision.damageStruct.hitRagdollPart != null) {
                        return collision.damageStruct.hitRagdollPart;
                    }
                }
            }
            return null;
        }

        private bool ApplyEmbeddedPose() {
            ItemPenetrationPacket penetration = itemNetworkData.penetration;
            var sync = ModManager.clientSync;
            if(penetration == null || item == null || item.mainHandler != null || item.holder != null || sync == null ||
               !sync.syncData.creatures.TryGetValue(penetration.creatureId, out CreatureNetworkData target) || target.creature == null) return false;

            Ragdoll ragdoll = target.creature.ragdoll;
            RagdollPart part = ragdoll?.GetPartByName(penetration.partName);
            if(part == null || !part.gameObject.activeInHierarchy) return false;

            if(item.ignoredRagdoll != ragdoll) item.IgnoreRagdollCollision(ragdoll);
            if(ReferenceEquals(embeddedRagdoll, null)) wasKinematicBeforeEmbedding = item.physicBody.isKinematic;
            embeddedRagdoll = ragdoll;
            if(!item.physicBody.isKinematic) item.physicBody.isKinematic = true;
            if(item.physicBody.useGravity) item.physicBody.useGravity = false;
            Transform anchor = part.transform;
            item.physicBody.Teleport(anchor.TransformPoint(penetration.position), anchor.rotation * penetration.rotation);
            return true;
        }

        private bool ClearEmbeddedCollision() {
            if(ReferenceEquals(embeddedRagdoll, null)) return false;
            if(item != null) {
                if(item.ignoredRagdoll == embeddedRagdoll) item.ResetRagdollCollision();
                if(item.mainHandler == null && item.holder == null) item.physicBody.isKinematic = wasKinematicBeforeEmbedding;
            }
            embeddedRagdoll = null;
            return true;
        }
        
        #region Register Events
        public override void ManagedOnEnable() {
            if(registeredEvents) return;
            if(itemNetworkData == null) return;
            
            RegisterEvents();
        }
        
        private bool registeredEvents = false;
		internal void RegisterEvents() {
			if(registeredEvents) return;

			itemNetworkData.clientsideItem.OnDespawnEvent += Item_OnDespawnEvent;
			itemNetworkData.clientsideItem.OnTelekinesisGrabEvent += Item_OnTelekinesisGrabEvent;

			for(int i = 0; i < itemNetworkData.clientsideItem.imbues.Count; i++) {
				Imbue imbue = itemNetworkData.clientsideItem.imbues[i];
				int index = i;

				imbue.OnImbueEnergyFilled += (imb, spellData, amount, change, eventTime) => {
					if(itemNetworkData.networkedId <= 0) return;
					if(lastImbueUpdate > Time.time - 0.25) return;

					if(spellData != null && eventTime == EventTime.OnStart) {
						new ItemImbuePacket(itemNetworkData.networkedId, spellData.id, index, amount + change).SendToServerReliable();
						lastImbueUpdate = Time.time;
					}
				};
				imbue.OnImbueEnergyDrained += (imb, spellData, amount, change, eventTime) => {
					if(itemNetworkData.networkedId <= 0) return;
					if(lastImbueUpdate > Time.time - 0.25) return;

					if(spellData != null && eventTime == EventTime.OnStart) {
						new ItemImbuePacket(itemNetworkData.networkedId, spellData.id, index, amount + change).SendToServerReliable();
						lastImbueUpdate = Time.time;
					}
				};
				imbue.OnImbueSpellChange += (imb, spellData, amount, change, eventTime) => {
					if(itemNetworkData.networkedId <= 0) return;
					if(lastImbueUpdate > Time.time - 0.25) return;

					if(spellData != null && eventTime == EventTime.OnEnd) {
						new ItemImbuePacket(itemNetworkData.networkedId, spellData.id, index, amount + change).SendToServerReliable();
						lastImbueUpdate = Time.time;
					}
				};
			}

			foreach(Handle handle in itemNetworkData.clientsideItem.handles) {
				handle.SlidingStateChange += Handle_SlidingStateChange;
			}

			itemNetworkData.clientsideItem.OnSnapEvent += Item_OnSnapEvent;
			itemNetworkData.clientsideItem.OnUnSnapEvent += Item_OnUnSnapEvent;
			itemNetworkData.clientsideItem.onOwnerChange += Item_OnOwnerChange;

			RegisterDamagerEvents();

			if(IsSending()) {
				OnHoldStateChanged();
			}
			else {
				itemNetworkData.UpdateHoldState(startingSync: true);
				itemNetworkData.ApplyValue(); // Same price as the original
				itemNetworkData.ApplyShopState(); // For sale, with price tag
			}
			UpdateItem();

			registeredEvents = true;
		}

		private void RegisterDamagerEvents() {
			foreach(Damager damager in item.GetComponentsInChildren<Damager>()) {
				damager.OnPenetrateEvent += Damager_PenetrateEvent;
				damager.OnUnpenetrateEvent += Damager_UnpenetrateEvent;
			}
		}
        #endregion
        
        #region Unregister Events
        public override void ManagedOnDisable() {
            UnregisterEvents();
        }

		internal void UnregisterEvents() {
			if(!registeredEvents) return;

			itemNetworkData.clientsideItem.OnDespawnEvent -= Item_OnDespawnEvent;
			itemNetworkData.clientsideItem.OnTelekinesisGrabEvent -= Item_OnTelekinesisGrabEvent;

			foreach(Handle handle in itemNetworkData.clientsideItem.handles) {
				handle.SlidingStateChange -= Handle_SlidingStateChange;
			}

			itemNetworkData.clientsideItem.OnSnapEvent -= Item_OnSnapEvent;
			itemNetworkData.clientsideItem.OnUnSnapEvent -= Item_OnUnSnapEvent;
			itemNetworkData.clientsideItem.onOwnerChange -= Item_OnOwnerChange;

			UnregisterDamagerEvents();

			registeredEvents = false;
		}

		private void UnregisterDamagerEvents() {
			foreach(Damager damager in item.GetComponentsInChildren<Damager>()) {
				damager.OnPenetrateEvent -= Damager_PenetrateEvent;
				damager.OnUnpenetrateEvent -= Damager_UnpenetrateEvent;
			}
		}
        #endregion
        
        #region Events
        internal void OnBreak(Breakable breakable, PhysicBody[] pieces) {
            if(!IsSending()) new ItemOwnerPacket(itemNetworkData.networkedId, true).SendToServerReliable();
            
            Vector3[] velocities = new Vector3[breakable.subBrokenBodies.Count];
            Vector3[] angularVelocities = new Vector3[breakable.subBrokenBodies.Count];
            for(int i = 0; i < velocities.Length; i++) {
                velocities[i] = breakable.subBrokenBodies[i].velocity * 10;
                angularVelocities[i] = breakable.subBrokenBodies[i].angularVelocity;
            }
            new ItemBreakPacket(itemNetworkData.networkedId, velocities, angularVelocities).SendToServerReliable();
        }
        
        private void Item_OnDespawnEvent(EventTime eventTime) {
            //if(!IsSending()) return;
            if(!ModManager.clientInstance.allowTransmission) return;
            
            if(  (itemNetworkData.holdingStates == null || itemNetworkData.holdingStates.Length == 0) // Check if the item isn't held by anything
              || (itemNetworkData.clientsideId > 0 && itemNetworkData.networkedId > 0)) { // Check if the item is already networked and is in ownership of the client
                new ItemDespawnPacket(itemNetworkData).SendToServerReliable();
                Log.Debug(Defines.CLIENT, $"Event: Item {itemNetworkData.dataId} ({itemNetworkData.networkedId}) is despawned.");
                
                ModManager.clientSync.syncData.items.TryRemove(itemNetworkData.networkedId, out _);
                
                itemNetworkData.networkedId = 0;
                
                Destroy(this);
            }
        }
        
        // If the player grabs an item with telekenesis, we give him control over the position data
        private void Item_OnTelekinesisGrabEvent(Handle handle, SpellTelekinesis teleGrabber) {
            if(IsSending()) return;
            
            new ItemOwnerPacket(itemNetworkData.networkedId, true).SendToServerReliable();
            itemNetworkData.SetOwnership(true);
        }

		// Racks and statues in the level, the holders of creatures and items have their own events (see NetworkCreature)
		private void Item_OnSnapEvent(Holder holder) {
			if(!WorldHolders.IsWorldHolder(holder)) return;
			if(!IsSending()) return; // Someone else put it there, we got told by them (or we are applying it right now)

			OnHoldStateChanged();
		}

		// Bought or sold, whoever did it tells the others. Doesn't need the ownership of the item.
		private void Item_OnOwnerChange(Item.Owner oldOwner, Item.Owner newOwner) {
			if(itemNetworkData.applyingShopState) return; // Got told by someone else
			if(itemNetworkData.networkedId <= 0) return;

			bool forSale = newOwner == Item.Owner.Shopkeeper;
			if(forSale == itemNetworkData.forSale) return;

			itemNetworkData.forSale = forSale;
			new ItemShopStatePacket(itemNetworkData).SendToServerReliable();
			Log.Debug(Defines.CLIENT, $"Event: Item {itemNetworkData.dataId} ({itemNetworkData.networkedId}) is {(forSale ? "now for sale" : "not for sale anymore")}.");
		}

		private void Item_OnUnSnapEvent(Holder holder) {
			if(!WorldHolders.IsWorldHolder(holder)) return;
			if(!IsSending()) return;

			OnHoldStateChanged();
		}

		private void Handle_SlidingStateChange(RagdollHand ragdollHand, bool sliding, Handle handle, float position, EventTime eventTime) {
			if(eventTime == EventTime.OnStart) return;
			if(!IsSending()) return;

			//TODO: Fix
			//itemNetworkData.axisPosition = position;
			new ItemSlidePacket(itemNetworkData).SendToServerUnreliable();
		}

		private void Damager_PenetrateEvent(Damager damager, CollisionInstance collisionInstance, EventTime eventTime) {
			if(eventTime == EventTime.OnStart) return;
			if(!IsSending()) return;

			Creature stabbedCreature = collisionInstance.GetAffectedCreature();
			if(stabbedCreature == null) return;
			NetworkCreature networkCreature = stabbedCreature.GetComponent<NetworkCreature>();
			if(networkCreature == null) return;

			Transform target = networkCreature.creature.transform;
			Vector3 localPoint = target.InverseTransformPoint(collisionInstance.contactPoint);
			Vector3 localItemPoint = item.transform.InverseTransformPoint(collisionInstance.contactPoint);

			Log.Debug(Defines.CLIENT, $"Event: Item {itemNetworkData.dataId} ({itemNetworkData.networkedId}) penetrated creature {networkCreature.creature.name} ({networkCreature.creatureNetworkData.networkedId}).");
			new DamagerPenetrationPacket(itemNetworkData.networkedId, networkCreature.creatureNetworkData.networkedId, localPoint, localItemPoint, true).SendToServerReliable();
		}
		
		private void Damager_UnpenetrateEvent(Damager damager, CollisionInstance collisionInstance, bool wentThrough, EventTime eventTime) {
			// We probably dont need that
			/*if(eventTime == EventTime.OnStart) return;
			if(!IsSending()) return;

			Creature stabbedCreature = collisionInstance.GetAffectedCreature();
			if(stabbedCreature == null) return;
			NetworkCreature networkCreature = stabbedCreature.GetComponent<NetworkCreature>();
			if(networkCreature == null) return;

			new DamagerPenetrationPacket(itemNetworkData.networkedId, networkCreature.creatureNetworkData.networkedId, false).SendToServerReliable();*/
		}
        #endregion
        
        internal bool hasSendedFirstTime = false;
        internal void OnHoldStateChanged() {
            if(itemNetworkData == null) return;
            
            if(itemNetworkData.holdingStates == null) itemNetworkData.holdingStates = new ItemHoldingState[0];
            
            ItemHoldingState[] holdingStates = itemNetworkData.holdingStates;
            //float axisPosition        = itemNetworkData.axisPosition;
            
            itemNetworkData.UpdateFromHolder();
            
            //if(itemNetworkData.axisPosition != axisPosition) {
            //    new ItemSlidePacket(itemNetworkData).SendToServerReliable();
            //}
            
            if(  hasSendedFirstTime
              && ItemHoldingState.Equals(itemNetworkData.holdingStates, holdingStates)) return; // Nothing changed so no need to send it again / Also check if it has even be sent, otherwise send it anyways. Side and Draw Slot have valid default values
            
            if(!IsSending()) {
                new ItemOwnerPacket(itemNetworkData.networkedId, true).SendToServerReliable();
                itemNetworkData.SetOwnership(true);
            }
            
            hasSendedFirstTime = true;
            if(itemNetworkData.holdingStates.Length > 0) {  // currently held by a creature
                new ItemSnapPacket(itemNetworkData).SendToServerReliable();
            } else if (itemNetworkData.holdingStates.Length > 0 || holdingStates.Length > 0) { // was held by a creature, but now is not anymore
                new ItemUnsnapPacket(itemNetworkData).SendToServerReliable();
            }
            SendHeldStab();
        }
        
        internal void UpdateItem() {
            bool owner = IsSending();
            if(!owner) {
                sentHeldStab = null;
                sentPenetration = null;
            }
            if(owner || itemNetworkData.penetration == null || item?.mainHandler != null) ClearEmbeddedCollision();
            UpdateHeldStab();
            UpdateActivation();
            
            if(item != null) {
                bool active = itemNetworkData.lastPositionTimestamp >= NetworkData.GetDataTimestamp() - Config.NET_COMP_DISABLE_DELAY;
                
                item.DisallowDespawn = !owner || item.data.type == ItemData.Type.Prop;
                item.physicBody.useGravity = owner || (!owner && !active);
                
                // Only manage kinematic for free-floating items - let B&S handle snapped/held items
                // B&S sets isKinematic=true in Holder.Snap() and isKinematic=false in Holder.UnSnap()
                // The holding states only know creatures and items as holders, a holder in the level (statue, weapon rack) has to be checked on the item itself
                bool isSnappedOrHeld = (itemNetworkData.holdingStates != null && itemNetworkData.holdingStates.Length > 0)
                                    || item.holder != null
                                    || item.isGripped;
                if(!isSnappedOrHeld) {
                    if(owner) {
                        item.physicBody.isKinematic = isKinematicItem; // Restore original state for owned items
                    } else {
                        // Items of others stay where the owner has them, also when no updates come in (resting in a shop / on a shelf).
                        // Letting them simulate made them slide off and jump back every second (ManagedUpdate places them on the synced position).
                        // Grabbing it (hand or telekinesis) takes the ownership, which makes it physical again.
                        item.physicBody.isKinematic = true;
                    }
                }
                
                // Check if the item is active and set the tick rate accordingly
                if(!owner && (active || itemNetworkData.heldStab != null || itemNetworkData.penetration != null)) {
                    // Item is active and receiving data, we want it to update every frame
                    NetworkComponentManager.SetTickRate(this, 1, ManagedLoops.Update);
                } else {
                    // Item is inactive and not receiving any new data, just update it from time to time
                    NetworkComponentManager.SetTickRate(this, UnityEngine.Random.Range(150, 250), ManagedLoops.Update);
                    if(lastTime == 0) lastTime = (int) Time.time;
                }
            } else {
                // Item is sending data, just update it from time to time, probably not necessary at all, but for good measure. The data sending step is done in a separate thread
                NetworkComponentManager.SetTickRate(this, UnityEngine.Random.Range(150, 250), ManagedLoops.Update);
            }
        }

		internal void UpdateIfNeeded() {
			if(NetworkComponentManager.GetTickRate(this, ManagedLoops.Update) != 1) {
				UpdateItem();
			}
		}

		
		internal void ApplyStabPosition(Creature creature, Vector3 localPoint, Vector3 localItemPoint) {
			if(creature == null || item?.physicBody?.rigidBody == null) return;
			
			Transform target = creature.transform;
			Vector3 worldPoint = target.TransformPoint(localPoint);
			Vector3 itemPointOffset = item.transform.TransformVector(localItemPoint);
			item.physicBody.rigidBody.position = worldPoint - itemPointOffset;
		}
	}
}