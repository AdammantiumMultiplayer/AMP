using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Helper {
    /// <summary>
    /// Holders that are part of the level (weapon racks, statues, wall mounts), not of a creature or an item.
    /// They don't have a network id, so they are identified by their place in the scene hierarchy, which is the same for every player in the same level.
    /// </summary>
    internal static class WorldHolders {

        internal static bool IsWorldHolder(Holder holder) {
            return holder != null && holder.creature == null && holder.parentItem == null;
        }

        /// <summary>
        /// Id of the holder, built from the scene and the names and sibling indices of the transforms down to it.
        /// The root object only goes by its name, the order of the root objects changes when things get spawned.
        /// </summary>
        internal static int GetId(Holder holder) {
            unchecked {
                uint hash = 2166136261;
                Transform current = holder.transform;
                while(current != null) {
                    hash = Hash(hash, current.name);
                    if(current.parent != null) hash = Hash(hash, current.GetSiblingIndex());
                    current = current.parent;
                }
                hash = Hash(hash, holder.gameObject.scene.name);
                return (int) hash;
            }
        }

        /// <summary>
        /// Finds the world holder with the given id. If several share it (same prefab placed twice), the one closest to the given position is used.
        /// </summary>
        internal static Holder Find(int id, Vector3 near) {
            Holder found = null;
            float foundDistance = float.MaxValue;
            foreach(Holder holder in Object.FindObjectsOfType<Holder>()) {
                if(!IsWorldHolder(holder)) continue;
                if(GetId(holder) != id) continue;

                float distance = (holder.transform.position - near).sqrMagnitude;
                if(distance < foundDistance) {
                    found = holder;
                    foundDistance = distance;
                }
            }
            return found;
        }

        private static uint Hash(uint hash, string text) {
            unchecked {
                if(text != null) {
                    foreach(char c in text) {
                        hash ^= c;
                        hash *= 16777619;
                    }
                }
                hash ^= '/';
                hash *= 16777619;
                return hash;
            }
        }

        private static uint Hash(uint hash, int value) {
            unchecked {
                for(int i = 0; i < 4; i++) {
                    hash ^= (byte) (value >> (i * 8));
                    hash *= 16777619;
                }
                return hash;
            }
        }
    }
}
