using AMP.Datatypes;
using AMP.GameInteraction;
using AMP.Network.Data.Sync;
using AMP.Extension;
using AMP.Network.Helper;
using AMP.Network.Packets.Implementation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Client.NetworkComponents {
    internal partial class NetworkItem {
        private MadluItemSync madluItem;

        private void RegisterMadluItem() {
            if(MadluContent.Available && MadluItemStatePacket.IsSupportedItem(item.data.id))
                madluItem = CreateMadluItemSync();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private MadluItemSync CreateMadluItemSync() => new MadluItemSync(this);

        private void UpdateMadluItem() => madluItem?.Update();
        internal void SendMadluItemState() => madluItem?.Send();

        private void UnregisterMadluItem() {
            madluItem?.Restore();
            madluItem = null;
        }

        internal static bool IsMadluGrappler(Item candidate) {
            return MadluContent.Available && candidate.data?.id == "MadluGrappleStaff" &&
                MadluItemSync.IsGrappler(candidate);
        }

        private sealed class MadluItemSync {
            private readonly NetworkItem owner;
            private Item item => owner.item;
            private ItemNetworkData itemNetworkData => owner.itemNetworkData;
            private bool IsSending() => owner.IsSending();

            private Chainblade saw;
            private bool sawReplica;
            private Action sawRotate;
            private Action sawAudio;
            private Action sawIndicator;
            private BladeExtender claws;
            private Item.HeldActionDelegate clawsAction;
            private Item.GrabDelegate clawsGrab;
            private Item.ReleaseDelegate clawsRelease;
            private bool? displayedClaws;
            private TetherFlail flail;
            private bool flailReplica;
            private Item.HeldActionDelegate flailAction;
            private Item.ReleaseDelegate flailRelease;
            private Item.HolderDelegate flailSnap;
            private Item.TelekinesisSpinEvent flailSpinStart;
            private Item.TelekinesisSpinEvent flailSpinEnd;
            private EffectInstance flailHeadEffect;
            private int flailVisualMode = -1;
            private GrappleStaff grappleStaff;
            private Item.HeldActionDelegate grappleAction;
            private Item.TelekinesisSpinEvent grappleSpin;
            private CollisionHandler.CollisionEvent grappleCollision;
            private Action dockGrappler;
            private GameObject grappleTether;
            private bool grappleReplica;
            private bool grappleWelded;
            private int grappleVisualState = -1;
            private Boomerang boomerang;
            private bool boomerangReplica;
            private Item.HeldActionDelegate boomerangAction;
            private FieldInfo boomerangTargets;
            private FieldInfo boomerangNextTarget;
            private FieldInfo boomerangTargeting;
            private EffectBuilder boomerangTrail;
            private EffectBuilder boomerangTargetEffect;
            private Dictionary<Creature, Marker> boomerangMarks;
            private List<Creature> removedMarks;
            private int grappleOwnedTarget;
            private ItemHolderType grappleOwnedTargetType;
            private ImbueTool imbueTool;
            private Item.HeldActionDelegate imbueToolAction;
            private Item.ReleaseDelegate imbueToolRelease;
            private Action updateImbueDots;
            private Action updateImbueRotation;
            private bool imbueToolReplica;
            private EffectBuilder remoteImbueOrb;
            private EffectBuilder remoteImbueRecharge;
            private Dictionary<(int itemId, int index), EffectInstance> imbueTransfers;
            private HashSet<(int itemId, int index)> activeTransfers;
            private List<(int itemId, int index)> removedTransfers;
            private int madluReadyFrame;
            private MadluItemStatePacket sentMadluState;
            private float nextContinuousUpdate;

            internal MadluItemSync(NetworkItem owner) {
                this.owner = owner;
                madluReadyFrame = Time.frameCount + 1;
                if(MadluItemStatePacket.IsImbueTool(item.data.id)) {
                    imbueTool = item.GetComponent<ImbueTool>();
                    if(imbueTool != null) {
                        imbueTransfers = new Dictionary<(int itemId, int index), EffectInstance>();
                        activeTransfers = new HashSet<(int itemId, int index)>();
                        removedTransfers = new List<(int itemId, int index)>();
                        imbueToolAction = BindGameMethod<Item.HeldActionDelegate>(imbueTool, "OnHeldAction");
                        imbueToolRelease = BindGameMethod<Item.ReleaseDelegate>(imbueTool, "OnUnGrab");
                        updateImbueDots = BindGameMethod<Action>(imbueTool, "UpdateDots");
                        updateImbueRotation = BindGameMethod<Action>(imbueTool, "UpdateRotation");
                    }
                    return;
                }
                if(item.data.id == "MadluBoomerang") {
                    boomerang = item.GetComponent<Boomerang>();
                    if(boomerang != null) {
                        boomerangMarks = new Dictionary<Creature, Marker>();
                        removedMarks = new List<Creature>();
                        boomerangAction = BindGameMethod<Item.HeldActionDelegate>(boomerang, "OnHeldAction");
                        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                        boomerangTargets = typeof(Boomerang).GetField("targets", flags);
                        boomerangNextTarget = typeof(Boomerang).GetField("nextTarget", flags);
                        boomerangTargeting = typeof(Boomerang).GetField("targeting", flags);
                    }
                    return;
                }
                if(item.data.id == "MadluGrappleStaff") {
                    grappleStaff = item.GetComponent<GrappleStaff>();
                    if(grappleStaff != null) {
                        grappleAction = BindGameMethod<Item.HeldActionDelegate>(grappleStaff, "HeldActionEvent");
                    grappleSpin = BindGameMethod<Item.TelekinesisSpinEvent>(grappleStaff, "ItemSpinAttempt");
                    grappleCollision = BindGameMethod<CollisionHandler.CollisionEvent>(grappleStaff, "GrapplerCollision");
                        dockGrappler = BindGameMethod<Action>(grappleStaff, "AttachToStaff");
                        foreach(var child in item.GetComponentsInChildren<Transform>(true)) {
                            if(child.name == "vfx_maldu_hook_link") {
                                grappleTether = child.gameObject;
                                break;
                            }
                        }
                    }
                    return;
                }
                if(item.data.id == "MadluFlail") {
                    flail = item.GetComponent<TetherFlail>();
                    if(flail != null) {
                        flailAction = BindGameMethod<Item.HeldActionDelegate>(flail, "OnHeldAction");
                        flailRelease = BindGameMethod<Item.ReleaseDelegate>(flail, "OnUnGrab");
                        flailSnap = BindGameMethod<Item.HolderDelegate>(flail, "OnSnapEvent");
                        flailSpinStart = BindGameMethod<Item.TelekinesisSpinEvent>(flail, "OnSpinStart");
                        flailSpinEnd = BindGameMethod<Item.TelekinesisSpinEvent>(flail, "OnSpinEnd");
                    }
                    return;
                }
                if(item.data.id == "MadluClaws") {
                    claws = item.GetComponent<BladeExtender>();
                    if(claws != null) {
                        clawsAction = claws.OnHeldAction;
                        clawsGrab = BindGameMethod<Item.GrabDelegate>(claws, "Item_OnGrabEvent");
                        clawsRelease = BindGameMethod<Item.ReleaseDelegate>(claws, "Item_OnUngrabEvent");
                    }
                    return;
                }
                if(item.data.id != "MadluChainblade") return;
                saw = item.GetComponentInChildren<Chainblade>(true);
                if(saw == null) return;
                sawRotate = BindGameMethod<Action>(saw, "UpdateMeshRotation");
                sawAudio = BindGameMethod<Action>(saw, "UpdateAudio");
                sawIndicator = BindGameMethod<Action>(saw, "UpdateIndicator");
            }

            private static T BindGameMethod<T>(MonoBehaviour component, string name) where T : class {
                return component.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)?
                    .CreateDelegate(typeof(T), component) as T;
            }

            internal void Update() {
                if(imbueTool != null) {
                    if(Time.frameCount >= madluReadyFrame && imbueTool.trigger != null) UpdateMadluImbueTool();
                    return;
                }
                if(boomerang != null) {
                    if(Time.frameCount >= madluReadyFrame && boomerang.item != null) UpdateMadluBoomerang();
                    return;
                }
                if(grappleStaff != null) {
                    if(Time.frameCount >= madluReadyFrame && grappleStaff.grappler != null) UpdateMadluGrapple();
                    return;
                }
                if(flail != null) {
                    if(Time.frameCount >= madluReadyFrame && flail.ball != null) UpdateMadluFlail();
                    return;
                }
                if(claws != null) {
                    UpdateMadluClaws();
                    return;
                }
                if(saw == null || saw.item == null || Time.frameCount < madluReadyFrame) return;
                if(IsSending()) {
                    if(sawReplica) {
                        sawReplica = false;
                        saw.enabled = true;
                        if(itemNetworkData.madluState is MadluItemStatePacket state) {
                            saw.autoRunning = (state.state & 4) != 0;
                            saw.runningTimeRemaining = state.secondaryValue;
                        }
                    }
                    return;
                }

                if(!sawReplica) {
                    // The native update auto-starts the saw for NPCs, including remote avatars.
                    saw.enabled = false;
                    item.damageMultiplier?.Remove(saw);
                    sawReplica = true;
                    sentMadluState = null;
                }

                var snapshot = itemNetworkData.madluState;
                saw.chainSpeed = (snapshot?.value ?? 0f) * saw.maxChainSpeed;
                saw.targetSpeed = ((snapshot?.state ?? 0) & 1) != 0 ? saw.maxChainSpeed : 0f;
                saw.isCutting = ((snapshot?.state ?? 0) & 2) != 0;
                sawRotate?.Invoke();
                sawAudio?.Invoke();
                sawIndicator?.Invoke();
            }

            internal void Send() {
                if(imbueTool != null) {
                    if(Time.frameCount >= madluReadyFrame && imbueTool.trigger != null) SendMadluImbueTool();
                    return;
                }
                if(boomerang != null) {
                    if(Time.frameCount >= madluReadyFrame && boomerang.item != null) SendMadluBoomerang();
                    return;
                }
                if(grappleStaff != null) {
                    if(Time.frameCount >= madluReadyFrame && grappleStaff.grappler != null) SendMadluGrapple();
                    return;
                }
                if(flail != null) {
                    if(Time.frameCount < madluReadyFrame || flail.ball == null) return;
                    bool docked = flail.mode == TetherFlail.Mode.Mace && flail.ball.transform.parent == item.transform;
                    var snapshot = new MadluItemStatePacket { state = (byte)((int)flail.mode | (docked ? 4 : 0)) };
                    if(!docked) {
                        snapshot.position = flail.ball.transform.position;
                        snapshot.rotation = flail.ball.transform.rotation;
                        snapshot.velocity = flail.ball.physicBody.velocity;
                    }
                    SendMadluSnapshot(snapshot);
                    return;
                }
                if(claws != null) {
                    var handler = item.mainHandler;
                    bool open = claws.open || (handler != null && handler.creature != null && !handler.creature.isPlayer);
                    SendMadluSnapshot(new MadluItemStatePacket { state = (byte)(open ? 1 : 0) });
                    return;
                }
                if(saw == null || saw.item == null || Time.frameCount < madluReadyFrame || saw.maxChainSpeed <= 0f) return;
                byte state = (byte)((saw.targetSpeed > 0f ? 1 : 0) | (saw.isCutting ? 2 : 0) | (saw.autoRunning ? 4 : 0));
                float speed = Mathf.Clamp01(saw.chainSpeed / saw.maxChainSpeed);
                SendMadluSnapshot(new MadluItemStatePacket {
                    state = state,
                    value = speed,
                    secondaryValue = Mathf.Clamp(saw.runningTimeRemaining, 0f, 120f)
                });
            }

            private void SendMadluSnapshot(MadluItemStatePacket snapshot) {
                var previous = sentMadluState;
                bool stateChanged = previous == null || snapshot.state != previous.state ||
                    snapshot.targetId != previous.targetId || snapshot.targetType != previous.targetType ||
                    snapshot.targetPart != previous.targetPart || !snapshot.targets.SequenceEqual(previous.targets) ||
                    (snapshot.value == 0f && previous.value != 0f) || (snapshot.value == 1f && previous.value != 1f);
                float now = Time.unscaledTime;
                if(!stateChanged) {
                    if(now < nextContinuousUpdate) return;
                    if(Mathf.Abs(snapshot.value - previous.value) < 0.025f &&
                       Mathf.Abs(snapshot.secondaryValue - previous.secondaryValue) < (saw != null ? 0.5f : 0.025f) &&
                       (snapshot.position - previous.position).sqrMagnitude < 0.0004f &&
                       Quaternion.Angle(snapshot.rotation, previous.rotation) < 2f &&
                       (snapshot.velocity - previous.velocity).sqrMagnitude < 0.04f &&
                       (snapshot.targetOffset - previous.targetOffset).sqrMagnitude < 0.0004f) return;
                }

                snapshot.itemId = itemNetworkData.networkedId;
                if(!snapshot.IsValidFor(itemNetworkData.dataId)) return;
                itemNetworkData.madluState = snapshot;
                snapshot.SendToServerReliable();
                sentMadluState = snapshot;
                nextContinuousUpdate = now + 0.1f;
            }

            private void UpdateMadluClaws() {
                if(IsSending()) {
                    RestoreMadluClaws();
                    return;
                }
                bool open = itemNetworkData.madluState?.state == 1;
                if(!displayedClaws.HasValue) {
                    item.OnHeldActionEvent -= clawsAction;
                    item.OnGrabEvent -= clawsGrab;
                    item.OnUngrabEvent -= clawsRelease;
                    sentMadluState = null;
                }
                if(displayedClaws == open) return;
                displayedClaws = open;
                // The native extension animation force-pierces only while open is true.
                claws.open = false;
                if(open) claws.Open();
                else claws.Close();
            }

            private void RestoreMadluClaws() {
                if(!displayedClaws.HasValue) return;
                if(item != null) {
                    item.OnHeldActionEvent += clawsAction;
                    item.OnGrabEvent += clawsGrab;
                    item.OnUngrabEvent += clawsRelease;
                }
                if(claws != null) claws.open = displayedClaws.Value;
                displayedClaws = null;
            }

            private void UpdateMadluFlail() {
                if(IsSending()) {
                    RestoreMadluFlail();
                    return;
                }
                if(!flailReplica) {
                    item.OnHeldActionEvent -= flailAction;
                    item.OnUngrabEvent -= flailRelease;
                    item.OnSnapEvent -= flailSnap;
                    item.OnTKSpinStart -= flailSpinStart;
                    item.OnTKSpinEnd -= flailSpinEnd;
                    flail.SetMode(TetherFlail.Mode.Mace);
                    flail.enabled = false;
                    flail.UnlockBall();
                    flail.DisableTether();
                    flail.SetColliderActive(false);
                    flail.ball.physicBody.isKinematic = true;
                    flailReplica = true;
                    sentMadluState = null;
                }

                int mode = (itemNetworkData.madluState?.state ?? 4) & 3;
                var snapshot = itemNetworkData.madluState;
                bool docked = snapshot == null || (snapshot.state & 4) != 0;
                Transform head = flail.ball.transform;
                if(docked) {
                    head.SetPositionAndRotation(flail.ballHook.position, flail.ballHook.rotation);
                } else if(flailVisualMode != mode) {
                    head.SetPositionAndRotation(snapshot.position, snapshot.rotation);
                } else {
                    float blend = Mathf.Clamp01(Time.deltaTime * 18f);
                    head.SetPositionAndRotation(Vector3.Lerp(head.position, snapshot.position, blend),
                        Quaternion.Slerp(head.rotation, snapshot.rotation, blend));
                }
                flail.SetTetherEffect(!docked && mode != (int)TetherFlail.Mode.Thrown);
                if(flailVisualMode != mode) {
                    flailHeadEffect?.End();
                    var effect = mode == (int)TetherFlail.Mode.Flail ? flail.module.flailEffect :
                        mode == (int)TetherFlail.Mode.Thrown ? flail.module.flightEffect : null;
                    flailHeadEffect = effect?.Spawn(head);
                    flailHeadEffect?.Play();
                    flailVisualMode = mode;
                }
                flailHeadEffect?.SetSpeed(Mathf.InverseLerp(flail.module.effectSpeedRange.x,
                    flail.module.effectSpeedRange.y, snapshot?.velocity.magnitude ?? 0f));
            }

            private void RestoreMadluFlail() {
                if(!flailReplica) return;
                flailHeadEffect?.End();
                flailHeadEffect = null;
                flailVisualMode = -1;
                flailReplica = false;
                if(flail == null || item == null || flail.ball == null) return;

                item.OnHeldActionEvent += flailAction;
                item.OnUngrabEvent += flailRelease;
                item.OnSnapEvent += flailSnap;
                item.OnTKSpinStart += flailSpinStart;
                item.OnTKSpinEnd += flailSpinEnd;
                flail.SetColliderActive(true);
                flail.SetTetherEffect(false);
                var snapshot = itemNetworkData?.madluState;
                if(snapshot == null || (snapshot.state & 4) != 0) {
                    flail.SetMode(TetherFlail.Mode.Mace);
                    flail.LockBall();
                } else {
                    flail.SetMode(TetherFlail.Mode.Flail);
                    flail.ball.physicBody.isKinematic = false;
                    flail.ball.physicBody.velocity = snapshot.velocity;
                    if((snapshot.state & 3) == (int)TetherFlail.Mode.Thrown) {
                        flail.mode = TetherFlail.Mode.Thrown;
                        flail.DisableTether();
                        flail.SetTetherEffect(false);
                    }
                }
                flail.enabled = true;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static bool IsGrappler(Item candidate) {
                var staff = candidate.despawnOverrideAction?.Target as GrappleStaff ??
                    candidate.GetComponentInParent<GrappleStaff>();
                return staff != null && staff.grappler == candidate;
            }

            private void SendMadluGrapple() {
                Item head = grappleStaff.grappler;
                var state = grappleStaff.currentState;
                var snapshot = new MadluItemStatePacket { state = (byte)state };
                if(state != GrappleStaff.State.Attached && state != GrappleStaff.State.SpearOpen) {
                    snapshot.position = head.transform.position;
                    snapshot.rotation = head.transform.rotation;
                    snapshot.velocity = head.physicBody.velocity;
                }

                RagdollPart part = grappleStaff.grappledCollisionHandler?.ragdollPart;
                var target = grappleStaff.grappledCreature;
                Transform anchor = null;
                if(target != null && SyncFunc.GetCreature(target, out snapshot.targetType, out snapshot.targetId)) {
                    if(part != null) snapshot.targetPart = part.name;
                    anchor = part != null ? part.transform : target.transform;
                } else if(grappleStaff.grappledItem != null &&
                          grappleStaff.grappledItem.GetComponent<NetworkItem>() is NetworkItem targetItem &&
                          targetItem.itemNetworkData?.networkedId > 0) {
                    snapshot.targetType = ItemHolderType.ITEM;
                    snapshot.targetId = targetItem.itemNetworkData.networkedId;
                    anchor = grappleStaff.grappledItem.transform;
                }
                if(anchor != null) snapshot.targetOffset = anchor.InverseTransformPoint(head.transform.position);
                if(grappleOwnedTarget != snapshot.targetId || grappleOwnedTargetType != snapshot.targetType) {
                    grappleOwnedTarget = snapshot.targetId;
                    grappleOwnedTargetType = snapshot.targetType;
                    var sync = ModManager.clientSync;
                    if(snapshot.targetType == ItemHolderType.CREATURE &&
                       sync.syncData.creatures.TryGetValue(snapshot.targetId, out var creature)) creature.RequestOwnership();
                    if(snapshot.targetType == ItemHolderType.ITEM &&
                       sync.syncData.items.TryGetValue(snapshot.targetId, out var targetItemSync) &&
                       targetItemSync.clientsideId <= 0 && targetItemSync.clientsideItem?.mainHandler == null &&
                       targetItemSync.clientsideItem?.holder == null) new ItemOwnerPacket(snapshot.targetId, true).SendToServerReliable();
                }
                SendMadluSnapshot(snapshot);
            }

            private void UpdateMadluGrapple() {
                if(IsSending()) {
                    RestoreMadluGrapple();
                    return;
                }
                Item head = grappleStaff.grappler;
                if(!grappleReplica) {
                    item.OnHeldActionEvent -= grappleAction;
                    item.OnTKSpinStart -= grappleSpin;
                    item.mainCollisionHandler.OnCollisionStartEvent -= grappleCollision;
                    head.mainCollisionHandler.OnCollisionStartEvent -= grappleCollision;
                    if(grappleStaff.currentState != GrappleStaff.State.Attached) dockGrappler?.Invoke();
                    grappleStaff.enabled = false;
                    grappleWelded = head.transform.IsChildOf(item.transform);
                    grappleReplica = true;
                    sentMadluState = null;
                }

                var snapshot = itemNetworkData.madluState;
                var state = (GrappleStaff.State)(snapshot?.state ?? 0);
                bool attached = state == GrappleStaff.State.Attached || state == GrappleStaff.State.SpearOpen || state == GrappleStaff.State.SpearStuck;
                bool extended = state == GrappleStaff.State.SpearOpen || state == GrappleStaff.State.SpearStuck;
                if(attached != grappleWelded) {
                    if(attached) item.mainCollisionHandler.WeldChildCollisionHandler(head.mainCollisionHandler);
                    else item.mainCollisionHandler.UnweldChildCollisionHandler(head.mainCollisionHandler);
                    grappleWelded = attached;
                }

                head.physicBody.isKinematic = true;
                head.physicBody.rigidBody.detectCollisions = attached;
                Transform endpoint = head.transform;
                Transform mount = grappleStaff.spearModeTransform;
                mount.localPosition = Vector3.MoveTowards(mount.localPosition, extended ? grappleStaff.spearModeOffset : Vector3.zero,
                    Time.deltaTime * grappleStaff.spearModeOffset.magnitude / Mathf.Max(0.01f, grappleStaff.module.spearToggleTime));
                if(attached) {
                    endpoint.SetParent(mount, false);
                    endpoint.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                } else {
                    if(endpoint.parent != null) endpoint.SetParent(null, true);
                    Transform anchor = GetMadluGrappleAnchor(snapshot);
                    Vector3 position = anchor != null ? anchor.TransformPoint(snapshot.targetOffset) : snapshot.position;
                    float blend = grappleVisualState == (int)state ? Mathf.Clamp01(Time.deltaTime * 18f) : 1f;
                    endpoint.SetPositionAndRotation(Vector3.Lerp(endpoint.position, position, blend),
                        Quaternion.Slerp(endpoint.rotation, snapshot.rotation, blend));
                }
                if(grappleTether != null && grappleTether.activeSelf != !attached) grappleTether.SetActive(!attached);
                grappleVisualState = (int)state;
            }

            private static Transform GetMadluGrappleAnchor(MadluItemStatePacket state) {
                if(state.targetType == ItemHolderType.ITEM &&
                   ModManager.clientSync.syncData.items.TryGetValue(state.targetId, out var item) && item.clientsideItem != null)
                    return item.clientsideItem.transform;
                if(state.targetId <= 0) return null;
                var creature = SyncFunc.GetCreature(state.targetType, state.targetId, includePlayer: true);
                if(creature == null) return null;
                if(string.IsNullOrEmpty(state.targetPart)) return creature.transform;
                return creature.ragdoll?.GetPartByName(state.targetPart)?.transform;
            }

            private void RestoreMadluGrapple() {
                if(!grappleReplica) return;
                grappleReplica = false;
                grappleVisualState = -1;
                grappleOwnedTarget = 0;
                grappleOwnedTargetType = ItemHolderType.NONE;
                if(grappleTether != null) grappleTether.SetActive(false);
                if(grappleStaff == null || item == null || grappleStaff.grappler == null) return;
                item.OnHeldActionEvent += grappleAction;
                item.OnTKSpinStart += grappleSpin;
                item.mainCollisionHandler.OnCollisionStartEvent += grappleCollision;
                grappleStaff.grappler.mainCollisionHandler.OnCollisionStartEvent += grappleCollision;
                grappleStaff.grappler.physicBody.rigidBody.detectCollisions = true;
                if(!grappleWelded) dockGrappler?.Invoke();
                grappleStaff.enabled = true;
            }

            private void SendMadluBoomerang() {
                bool targeting = boomerangTargeting?.GetValue(boomerang) is bool aiming && aiming;
                var snapshot = new MadluItemStatePacket {
                    state = (byte)((targeting ? 1 : 0) | (boomerang.flying ? 2 : 0) | (boomerang.returning ? 4 : 0)),
                    targetId = GetBoomerangTargetId(boomerangNextTarget?.GetValue(boomerang) as Creature)
                };
                if(boomerangTargets?.GetValue(boomerang) is List<Creature> targets && targets.Count > 0) {
                    snapshot.targets = targets.Select(GetBoomerangTargetId).Where(id => id > 0).Distinct().Take(16).ToArray();
                }
                SendMadluSnapshot(snapshot);
            }

            private static int GetBoomerangTargetId(Creature creature) {
                return creature != null && SyncFunc.GetCreature(creature, out var type, out int id) &&
                    type == ItemHolderType.CREATURE ? id : 0;
            }

            private void UpdateMadluBoomerang() {
                if(IsSending()) {
                    RestoreMadluBoomerang();
                    return;
                }
                if(!boomerangReplica) {
                    if(boomerang.flying) boomerang.StopFlying();
                    item.OnUngrabEvent -= boomerang.OnUnGrab;
                    item.OnGrabEvent -= boomerang.OnGrab;
                    item.OnTelekinesisReleaseEvent -= boomerang.OnTkUnGrab;
                    item.OnHeldActionEvent -= boomerangAction;
                    item.mainCollisionHandler.OnCollisionStartEvent -= boomerang.OnCollision;
                    boomerang.enabled = false;
                    boomerangReplica = true;
                    sentMadluState = null;
                }

                var snapshot = itemNetworkData.madluState;
                byte state = snapshot?.state ?? 0;
                if((state & 2) != 0) {
                    if(boomerangTrail == null) boomerangTrail = boomerang.module.trailEffectData?.Build(item.transform).Play();
                } else if(boomerangTrail != null) {
                    boomerangTrail.End();
                    boomerangTrail = null;
                }
                if((state & 1) != 0) {
                    if(boomerangTargetEffect == null) boomerangTargetEffect = boomerang.module.targetModeEffectData?.Build(item.transform).Play();
                } else if(boomerangTargetEffect != null) {
                    boomerangTargetEffect.End();
                    boomerangTargetEffect = null;
                }

                if(snapshot == null) return;
                if(boomerangMarks.Count > 0) {
                    foreach(var mark in boomerangMarks) {
                        int id = GetBoomerangTargetId(mark.Key);
                        if(id > 0 && (id == snapshot.targetId || snapshot.targets.Contains(id))) continue;
                        mark.Value?.Destroy();
                        removedMarks.Add(mark.Key);
                    }
                    foreach(var target in removedMarks) boomerangMarks.Remove(target);
                    removedMarks.Clear();
                }
                foreach(int id in snapshot.targets) AddMadluBoomerangMark(id);
                AddMadluBoomerangMark(snapshot.targetId);
            }

            private void AddMadluBoomerangMark(int id) {
                if(id <= 0) return;
                Creature target = SyncFunc.GetCreature(ItemHolderType.CREATURE, id);
                if(target == null || target.centerEyes == null || boomerangMarks.ContainsKey(target)) return;
                boomerangMarks.Add(target, null);
                Marker.Get(marker => {
                    if(marker == null) return;
                    if(boomerangReplica && target != null && target.centerEyes != null &&
                       boomerangMarks.TryGetValue(target, out var current) && current == null) {
                        boomerangMarks[target] = marker.At(target.centerEyes).OnEntity(target);
                    } else marker.Destroy();
                }, target.centerEyes.position);
            }

            private void RestoreMadluBoomerang() {
                if(!boomerangReplica) return;
                boomerangReplica = false;
                boomerangTrail?.End();
                boomerangTargetEffect?.End();
                boomerangTrail = boomerangTargetEffect = null;
                foreach(var marker in boomerangMarks.Values) marker?.Destroy();
                boomerangMarks.Clear();
                if(boomerang == null || item == null) return;
                item.OnUngrabEvent += boomerang.OnUnGrab;
                item.OnGrabEvent += boomerang.OnGrab;
                item.OnTelekinesisReleaseEvent += boomerang.OnTkUnGrab;
                item.OnHeldActionEvent += boomerangAction;
                item.mainCollisionHandler.OnCollisionStartEvent += boomerang.OnCollision;
                boomerang.enabled = true;
            }

            private void SendMadluImbueTool() {
                if(imbueTool.module == null || imbueTool.module.maxEnergy <= 0f) return;
                var snapshot = new MadluItemStatePacket {
                    state = (byte)((imbueTool.imbuing ? 1 : 0) | (imbueTool.depleted ? 2 : 0)),
                    value = Mathf.Clamp01(imbueTool.energy / imbueTool.module.maxEnergy),
                    secondaryValue = Mathf.Clamp01(imbueTool.intensity)
                };
                if(imbueTool.imbuing) {
                    var targets = new List<int>();
                    foreach(var target in imbueTool.imbueObjects) {
                        if(target?.effectInstance == null || target.colliderGroup?.imbue == null) continue;
                        var weapon = target.colliderGroup.collisionHandler?.item;
                        if(weapon == null || !(weapon.GetComponent<NetworkItem>() is NetworkItem networkWeapon) ||
                           !(networkWeapon.itemNetworkData?.networkedId > 0)) continue;
                        int index = weapon.imbues.IndexOf(target.colliderGroup.imbue);
                        if(index < 0 || index > byte.MaxValue) continue;
                        targets.Add(networkWeapon.itemNetworkData.networkedId);
                        targets.Add(index);
                        if(targets.Count == 16) break;
                    }
                    if(targets.Count > 0) snapshot.targets = targets.ToArray();
                }
                SendMadluSnapshot(snapshot);
            }

            private void UpdateMadluImbueTool() {
                if(IsSending()) {
                    RestoreMadluImbueTool();
                    return;
                }
                if(!imbueToolReplica) {
                    item.OnHeldActionEvent -= imbueToolAction;
                    item.OnUngrabEvent -= imbueToolRelease;
                    imbueTool.imbuing = false;
                    imbueTool.orbEffect?.End();
                    imbueTool.rechargeEffect?.End();
                    imbueTool.orbEffect = imbueTool.rechargeEffect = null;
                    foreach(var target in imbueTool.imbueObjects) {
                        target.effectInstance?.End();
                        target.effectInstance = null;
                    }
                    imbueTool.enabled = false;
                    imbueToolReplica = true;
                    sentMadluState = null;
                }
                var snapshot = itemNetworkData.madluState;
                if(snapshot == null || imbueTool.module?.imbueSpellData == null) return;
                bool charging = (snapshot.state & 1) != 0;
                imbueTool.energy = snapshot.value * imbueTool.module.maxEnergy;
                imbueTool.depleted = (snapshot.state & 2) != 0;
                updateImbueDots?.Invoke();
                updateImbueRotation?.Invoke();
                Transform origin = imbueTool.trigger.transform;
                if(charging) {
                    if(remoteImbueOrb == null) remoteImbueOrb = imbueTool.module.imbueSpellData.chargeEffectData?.Build(origin).Play();
                    remoteImbueOrb?.SetIntensity(snapshot.secondaryValue * imbueTool.module.maxOrbIntensity * snapshot.value);
                } else if(remoteImbueOrb != null) {
                    remoteImbueOrb.End();
                    remoteImbueOrb = null;
                }
                if(!charging && snapshot.value < 1f) {
                    if(remoteImbueRecharge == null) remoteImbueRecharge = imbueTool.module.rechargeEffectData?.Build(origin).Play();
                    remoteImbueRecharge?.SetIntensity(snapshot.value);
                } else if(remoteImbueRecharge != null) {
                    remoteImbueRecharge.End();
                    remoteImbueRecharge = null;
                }
                UpdateMadluImbueTransfers(charging ? snapshot.targets : Array.Empty<int>(), origin);
            }

            private void UpdateMadluImbueTransfers(int[] targets, Transform origin) {
                var sync = ModManager.clientSync;
                activeTransfers.Clear();
                for(int i = 0; i < targets.Length; i += 2) {
                    var key = (itemId: targets[i], index: targets[i + 1]);
                    if(!sync.syncData.items.TryGetValue(key.itemId, out var data) || data.clientsideItem == null ||
                       key.index >= data.clientsideItem.imbues.Count) continue;
                    var group = data.clientsideItem.imbues[key.index]?.colliderGroup;
                    if(group == null) continue;
                    var renderer = group.imbueEffectRenderer != null ? group.imbueEffectRenderer : group.imbueEmissionRenderer;
                    if(renderer == null) continue;
                    activeTransfers.Add(key);
                    if(imbueTransfers.ContainsKey(key)) continue;
                    var effect = imbueTool.module.imbueSpellData.imbueTransferEffectData?.Spawn(origin);
                    if(effect == null) continue;
                    effect.SetSource(origin);
                    effect.SetRenderer(renderer, secondary: false);
                    effect.SetTarget(renderer.transform);
                    effect.SetIntensity(1f);
                    effect.Play();
                    imbueTransfers[key] = effect;
                }
                foreach(var transfer in imbueTransfers) {
                    if(activeTransfers.Contains(transfer.Key)) continue;
                    transfer.Value.End();
                    removedTransfers.Add(transfer.Key);
                }
                foreach(var key in removedTransfers) imbueTransfers.Remove(key);
                removedTransfers.Clear();
            }

            private void RestoreMadluImbueTool() {
                if(!imbueToolReplica) return;
                imbueToolReplica = false;
                remoteImbueOrb?.End();
                remoteImbueRecharge?.End();
                remoteImbueOrb = remoteImbueRecharge = null;
                foreach(var effect in imbueTransfers.Values) effect.End();
                imbueTransfers.Clear();
                if(imbueTool == null || item == null) return;
                item.OnHeldActionEvent += imbueToolAction;
                item.OnUngrabEvent += imbueToolRelease;
                imbueTool.enabled = true;
            }

            internal void Restore() {
                RestoreMadluImbueTool();
                RestoreMadluBoomerang();
                RestoreMadluGrapple();
                RestoreMadluFlail();
                RestoreMadluClaws();
                if(sawReplica && saw != null) saw.enabled = true;
            }
        }
    }
}
