using AMP.Datatypes;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using System;
using System.Collections.Generic;
using System.Reflection;
using ThunderRoad;
using ThunderRoad.Skill.Spell;

namespace AMP.Network.Client.NetworkComponents {
    internal partial class NetworkItem {
        private static readonly FieldInfo itemHeldAction = typeof(Item).GetField(nameof(Item.OnHeldActionEvent), BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo handleHeldAction = typeof(Handle).GetField(nameof(Handle.OnHeldActionEvent), BindingFlags.Instance | BindingFlags.NonPublic);
        private const int InfernoSlots = 32;

        private Item activationItem;
        private ItemActivationPacket remoteInfernoGrip;
        private Dictionary<int, EffectInstance> infernoEffects;
        private RagdollHand infernoHand;
        private uint sentInfernoMask;

        private void RegisterActivation() {
            activationItem = item;
            activationItem.OnHeldActionEvent += OnHeldAction;
        }

        private void UnregisterActivation() {
            if(activationItem != null) activationItem.OnHeldActionEvent -= OnHeldAction;
            activationItem = null;
            sentInfernoMask = 0;
            infernoHand = null;
            StopInfernoEffects();
            itemNetworkData?.ClearPendingActivations();
        }

        private bool CanSendActivation() {
            var client = ModManager.clientInstance;
            return IsSending() && itemNetworkData.networkedId > 0 && client?.netclient?.IsConnected == true && client.allowTransmission;
        }

        private void OnHeldAction(RagdollHand hand, Handle handle, Interactable.Action action) {
            if(!ItemActivationPacket.IsUseAction(action) || !CanSendActivation() ||
               hand == null || hand.creature == null || hand.creature != Player.currentCreature) return;

            bool replay = item.data?.owner != null ||
                (action == Interactable.Action.AlternateUseStart && item.data?.id != "MadluClaws" &&
                 item.GetComponent<BladeExtender>() != null);
            SendActivation(hand, handle, action, replay);
        }

        private void SendActivation(RagdollHand hand, Handle handle, Interactable.Action action, bool replayAction) {
            int index = item.handles.IndexOf(handle) + 1;
            if(index <= 0 || index > byte.MaxValue) return;
            uint mask = ReadInfernoMask();
            bool updateInferno = mask != sentInfernoMask;
            if(!replayAction && !updateInferno) return;

            new ItemActivationPacket {
                itemId = itemNetworkData.networkedId,
                handleIndex = (byte) index,
                side = hand.side,
                action = action,
                replayAction = replayAction,
                updateInferno = updateInferno,
                infernoMask = mask
            }.SendToServerReliable();

            if(updateInferno) {
                sentInfernoMask = mask;
                infernoHand = mask != 0 ? hand : null;
            }
        }

        private static EffectData GetInfernoEffect() {
            return (Catalog.GetData<SkillData>("InfernoStaff", false) as SkillInfernoStaff)?.flamethrowerEffectData;
        }

        private uint ReadInfernoMask() {
            uint mask = 0;
            for(int i = 0; i < item.imbues.Count && i < InfernoSlots; i++) {
                var spray = item.imbues[i]?.colliderGroup?.imbueShoot?.GetComponent<Flamethrower>();
                if(spray != null && spray.firing && spray.effectInstance?.effectData != null &&
                   spray.effectInstance.effectData == GetInfernoEffect()) mask |= 1u << i;
            }
            return mask;
        }

        private void UpdateActivation() {
            if(IsSending()) {
                if(remoteInfernoGrip != null) StopInfernoEffects();
                if(sentInfernoMask != 0) {
                    Handle handle = infernoHand != null ? infernoHand.grabbedHandle : null;
                    if(handle == null || handle.item != item) {
                        sentInfernoMask = 0;
                        infernoHand = null;
                    } else if(CanSendActivation()) {
                        SendActivation(infernoHand, handle, Interactable.Action.UseStop, false);
                    }
                }
            } else {
                sentInfernoMask = 0;
                infernoHand = null;
                CheckActivationGrip();
            }
            itemNetworkData?.ReplayPendingActivations();
        }

        internal void CheckActivationGrip() {
            if(remoteInfernoGrip == null) return;
            var sync = ModManager.clientSync;
            if(ModManager.clientInstance?.allowTransmission != true || sync == null ||
               !sync.syncData.items.TryGetValue(itemNetworkData.networkedId, out var current) || current != itemNetworkData ||
               !remoteInfernoGrip.MatchesGrip(itemNetworkData.holdingStates)) StopInfernoEffects();
        }

        internal bool TryReplayActivation(ItemActivationPacket packet) {
            if(IsSending() || packet.handleIndex == 0 || packet.handleIndex > item.handles.Count) return true;
            Handle handle = item.handles[packet.handleIndex - 1];
            if(handle == null) return true;
            RagdollHand hand = SyncFunc.GetCreature(ItemHolderType.PLAYER, packet.playerId)?.GetHand(packet.side);
            if(hand == null || hand.grabbedHandle != handle) return false;

            try {
                if(packet.updateInferno) ApplyInfernoEffects(packet);
                if(packet.replayAction) ReplayItemAction(hand, handle, packet.action);
            } catch(Exception e) {
                Log.Err(e);
            }
            return true;
        }

        private void ReplayItemAction(RagdollHand hand, Handle handle, Interactable.Action action) {
            bool modded = item.data?.owner != null;
            // Calling HeldAction also runs native imbue use and handle movement.
            if(itemHeldAction?.GetValue(item) is Item.HeldActionDelegate itemAction) {
                foreach(Item.HeldActionDelegate listener in itemAction.GetInvocationList()) {
                    if(listener.Target is BladeExtender || (modded && IsModListener(listener))) listener(hand, handle, action);
                }
            }
            if(modded && handleHeldAction?.GetValue(handle) is Handle.ActionDelegate handleAction) {
                foreach(Handle.ActionDelegate listener in handleAction.GetInvocationList()) {
                    if(IsModListener(listener)) listener(hand, action);
                }
            }
        }

        private static bool IsModListener(Delegate listener) {
            Assembly assembly = listener.Method.DeclaringType?.Assembly;
            return assembly != null && assembly != typeof(Item).Assembly && assembly != typeof(NetworkItem).Assembly;
        }

        private void ApplyInfernoEffects(ItemActivationPacket packet) {
            if(packet.infernoMask == 0) {
                StopInfernoEffects();
                return;
            }
            EffectData effectData = GetInfernoEffect();
            if(effectData == null) return;
            if(infernoEffects == null) infernoEffects = new Dictionary<int, EffectInstance>();
            remoteInfernoGrip = packet;
            for(int i = 0; i < item.imbues.Count && i < InfernoSlots; i++) {
                if((packet.infernoMask & (1u << i)) == 0) {
                    if(infernoEffects.TryGetValue(i, out var effect)) {
                        effect.End();
                        infernoEffects.Remove(i);
                    }
                } else if(!infernoEffects.ContainsKey(i)) {
                    var tip = item.imbues[i]?.colliderGroup?.imbueShoot;
                    if(tip == null) continue;
                    EffectInstance effect = effectData.Spawn(tip);
                    if(effect == null) continue;
                    infernoEffects.Add(i, effect);
                    effect.Play();
                }
            }
        }

        private void StopInfernoEffects() {
            remoteInfernoGrip = null;
            if(infernoEffects == null) return;
            foreach(EffectInstance effect in infernoEffects.Values) effect.End();
            infernoEffects.Clear();
        }
    }
}
