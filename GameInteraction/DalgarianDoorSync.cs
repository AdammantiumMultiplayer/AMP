using AMP.Extension;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using System;
using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class DalgarianDoorSync {
        internal const string LevelId = "DungeonDalgarian";

        private readonly Dictionary<DalgarianDoor, DoorReplica> doors = new Dictionary<DalgarianDoor, DoorReplica>();
        private readonly Dictionary<string, DalgarianDoorStatePacket> states = new Dictionary<string, DalgarianDoorStatePacket>();
        private readonly List<DalgarianDoor> unloaded = new List<DalgarianDoor>();
        private float nextScan;

        internal void Receive(DalgarianDoorStatePacket packet) {
            if(Level.current?.data?.id == LevelId && Level.seed == packet.seed)
                states[packet.doorId] = packet;
        }

        internal void Update() {
            if(ModManager.clientInstance?.allowTransmission != true || LevelInfo.IsLoading() || Level.current.data.id != LevelId) return;

            float now = Time.unscaledTime;
            if(now >= nextScan) {
                nextScan = now + 0.5f;
                FindDoors();
            }

            foreach(var entry in doors) {
                DalgarianDoor door = entry.Key;
                if(door == null || !door.isActiveAndEnabled) continue;
                DoorReplica replica = entry.Value;
                if(states.TryGetValue(replica.Id, out var state)) replica.Receive(state);

                if(replica.NeedsApply) {
                    if(replica.TryApply(door.state, now) && door.animator.isActiveAndEnabled && door.animator.isInitialized &&
                        !door.animator.GetCurrentAnimatorStateInfo(0).IsName("InitMechanism")) {
                        if(replica.Open) door.OpenDoor();
                        else door.CloseDoor();
                    }
                } else if(replica.TryObserve(door.state)) {
                    new DalgarianDoorStatePacket { seed = Level.seed, doorId = replica.Id, open = replica.Open }.SendToServerReliable();
                }
            }
        }

        private void FindDoors() {
            foreach(var entry in doors) {
                if(entry.Key == null) unloaded.Add(entry.Key);
            }
            foreach(var door in unloaded) doors.Remove(door);
            unloaded.Clear();

            foreach(var door in UnityEngine.Object.FindObjectsOfType<DalgarianDoor>()) {
                if(doors.ContainsKey(door) || door.nonInteractive || door.frontHandle == null ||
                    door.backHandle == null || door.animator == null) continue;

                var area = door.GetComponentInParent<Area>();
                if(area == null || area.spawnableArea == null) continue;
                Transform root = area.transform;
                string path = "";
                // The prefab path stops at the room so local spawn order can't change it.
                for(Transform part = door.transform; part != root; part = part.parent)
                    path = $"/{part.GetSiblingIndex()}/{part.name}{path}";

                string id = GetDoorId(area.spawnableArea.AreaDataId, area.spawnableArea.Position, path);
                if(id.Length <= DalgarianDoorStatePacket.MaxIdLength)
                    doors.Add(door, new DoorReplica(id, door.openOnStart));
            }
        }

        internal static string GetDoorId(string room, Vector3 position, string prefabPath) {
            int x = Mathf.RoundToInt(position.x * 100f);
            int y = Mathf.RoundToInt(position.y * 100f);
            int z = Mathf.RoundToInt(position.z * 100f);
            return FormattableString.Invariant($"{room}@{x},{y},{z}{prefabPath}");
        }

        internal void Reset() {
            doors.Clear();
            states.Clear();
            nextScan = 0f;
        }

        internal sealed class DoorReplica {
            internal string Id { get; }
            internal bool Open { get; private set; }
            internal bool NeedsApply { get; private set; }
            private DalgarianDoorStatePacket snapshot;
            private float nextApply;

            internal DoorReplica(string id, bool open) {
                Id = id;
                Open = open;
            }

            internal void Receive(DalgarianDoorStatePacket packet) {
                if(snapshot == packet) return;
                snapshot = packet;
                Open = packet.open;
                NeedsApply = true;
                nextApply = 0f;
            }

            internal bool TryObserve(DalgarianDoor.State state) {
                bool open = IsOpeningOrOpen(state);
                if(open == Open) return false;
                Open = open;
                return true;
            }

            internal bool TryApply(DalgarianDoor.State state, float now) {
                if(IsOpeningOrOpen(state) == Open) {
                    NeedsApply = false;
                    return false;
                }

                // The native method can only reverse the door once it reaches an endpoint.
                if(now < nextApply || (state != DalgarianDoor.State.Closed && state != DalgarianDoor.State.Opened)) return false;
                nextApply = now + 0.5f;
                return true;
            }

            private static bool IsOpeningOrOpen(DalgarianDoor.State state) {
                return state == DalgarianDoor.State.Opening || state == DalgarianDoor.State.Opened;
            }
        }
    }
}

