using AMP.Extension;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.GameInteraction {
    internal sealed class MadluLightningSync {
        internal const string LevelId = "MadluMountains";

        private LightningStriker striker;
        private bool replica;
        private bool previousAutoStrike;
        private float nextStrikerLookup;
        private readonly Dictionary<Vector3, Telegraph> telegraphs = new Dictionary<Vector3, Telegraph>();
        private readonly List<Vector3> finished = new List<Vector3>();

        private struct Telegraph {
            internal EffectBuilder effect;
            internal float start;
            internal float duration;
        }

        internal static bool IsMadluLoaded() {
            return !LevelInfo.IsLoading() && Level.current?.data?.id == LevelId;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Update() {
            if(ModManager.clientInstance?.allowTransmission != true || !IsMadluLoaded()) {
                Stop();
                return;
            }
            if(!FindStriker()) return;

            bool observing = !CrystalHuntSync.IsSource;
            if(observing != replica) {
                replica = observing;
                if(replica) {
                    previousAutoStrike = striker.autoStrike;
                    striker.autoStrike = false;
                    striker.StopAllCoroutines();
                } else {
                    striker.autoStrike = previousAutoStrike;
                    ClearTelegraphs();
                }
            }
            if(telegraphs.Count == 0) return;
            foreach(var entry in telegraphs) {
                float progress = (Time.time - entry.Value.start) / entry.Value.duration;
                if(progress >= 1f) finished.Add(entry.Key);
                else entry.Value.effect.SetSpeed(Mathf.Clamp01(progress));
            }
            foreach(var position in finished) EndTelegraph(position);
            finished.Clear();
        }

        private bool FindStriker() {
            if(striker != null) return true;
            if(Time.unscaledTime < nextStrikerLookup) return false;
            nextStrikerLookup = Time.unscaledTime + 0.5f;
            striker = Object.FindObjectOfType<LightningStriker>();
            if(striker == null) return false;
            striker.OnLightningTelegraph += SendTelegraph;
            striker.OnLightningStrike += SendStrike;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Apply(MadluLightningPacket packet) {
            if(CrystalHuntSync.IsSource || !FindStriker()) return;
            EndTelegraph(packet.position);
            if(packet.chargeTime > 0f) {
                var effect = Catalog.GetData<EffectData>(striker.telegraphEffectId, false)?.Build(packet.position, Quaternion.identity);
                if(effect != null) {
                    effect.SetIntensity(packet.chargeTime / 10f).Play();
                    telegraphs[packet.position] = new Telegraph { effect = effect, start = Time.time, duration = packet.chargeTime };
                }
                return;
            }

            striker.PlayBoltEffect(packet.position + Vector3.up * striker.boltHeight, packet.position);
            Catalog.GetData<EffectData>(striker.impactEffectId, false)?.Spawn(packet.position, Quaternion.identity)?.Play();
            striker.LightUpTheSky();
            foreach(var entity in ThunderEntity.InRadiusNaive(packet.position, packet.radius)) {
                if(entity is Creature creature) {
                    if(creature != Player.currentCreature && creature.GetComponent<NetworkCreature>()?.IsSending() != true) continue;
                    if(creature == Player.currentCreature && striker.PlayerHoldingUpWeapon(packet.position, out var held, out var hit)) {
                        striker.HitPlayerWeapon(packet.position, held, hit);
                        continue;
                    }
                } else if(!(entity is Item item) || item.GetComponent<NetworkItem>()?.IsSending() != true) continue;
                striker.HitEntity(entity, packet.position, packet.radius, (LightningStriker.StrikeType)packet.cause);
            }
        }

        private void SendTelegraph(Vector3 position, float chargeTime, float radius, LightningStriker.StrikeType cause) {
            if(chargeTime > 0f) Send(position, chargeTime, radius, cause);
        }

        private void SendStrike(Vector3 position, float radius, LightningStriker.StrikeType cause) {
            Send(position, 0f, radius, cause);
        }

        private static void Send(Vector3 position, float chargeTime, float radius, LightningStriker.StrikeType cause) {
            if(!CrystalHuntSync.IsSource || ModManager.clientInstance?.allowTransmission != true ||
               !MadluLightningPacket.IsReplicatedStrike((byte)cause)) return;
            new MadluLightningPacket { position = position, radius = radius, chargeTime = chargeTime, cause = (byte)cause }.SendToServerReliable();
        }

        private void EndTelegraph(Vector3 position) {
            if(!telegraphs.TryGetValue(position, out var telegraph)) return;
            telegraph.effect.End();
            telegraphs.Remove(position);
        }

        private void ClearTelegraphs() {
            foreach(var telegraph in telegraphs.Values) telegraph.effect.End();
            telegraphs.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Stop() {
            if(striker != null) {
                striker.OnLightningTelegraph -= SendTelegraph;
                striker.OnLightningStrike -= SendStrike;
                if(replica) striker.autoStrike = previousAutoStrike;
            }
            striker = null;
            replica = false;
            nextStrikerLookup = 0f;
            ClearTelegraphs();
        }
    }
}
