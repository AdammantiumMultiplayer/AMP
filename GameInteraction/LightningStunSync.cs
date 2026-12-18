using AMP.Extension;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using System;
using System.Collections.Generic;
using System.Reflection;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.GameInteraction {
    internal static class LightningStunSync {
        internal const float MaxDuration = 30f;
        private const string StatusId = "Electrocute";
        private static readonly FieldInfo statusHandlers = typeof(Status<StatusDataElectrocute>)
            .GetField("handlers", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly SpellCastLightning.BoltHitColliderGroupEvent suppressOwnerReplay = SuppressOwnerReplay;
        private static StatusData replayStatus;

        internal static void Report(CreatureNetworkData target, ref float lastExpiry) {
            var sync = ModManager.clientSync;
            var player = sync?.syncData.myPlayerData;
            var source = player?.creature;
            var creature = target?.creature;
            if(statusHandlers == null || ModManager.clientInstance?.allowTransmission != true || player == null ||
               !player.HasAvatar(player.avatarGeneration) || source == null || source != Player.currentCreature ||
               creature == null || !creature.initialized || creature.isPlayer || creature.isKilled ||
               target.networkedId <= 0 || target.awaitingDespawn || target.isSpawning ||
               !sync.syncData.creatures.TryGetValue(target.networkedId, out var tracked) || tracked != target ||
               sync.syncData.owningCreatures.Contains(target.networkedId) || LevelInfo.IsLoading()) return;

            var data = Catalog.GetData<StatusData>(StatusId, false);
            var manager = StatusManager.Instance;
            if(data == null || manager == null) return;

			if(!manager.TryGetStatus(creature, data, out var status) ||
			   !(status is Electrocute electrocute)) return;
            
			float now = Time.time;
            float expiry = FindLocalExpiry(electrocute, source, now);
            if(expiry <= now || expiry <= lastExpiry) return;
            new LightningStunPacket {
                targetId = target.networkedId,
                avatarGeneration = player.avatarGeneration,
                duration = expiry - now
            }.SendToServerReliable();
            lastExpiry = expiry;
        }

        private static float FindLocalExpiry(Electrocute status, Creature source, float now) {
            // RemainingDuration combines the timers for all sources of electrocution.
            var handlers = (Dictionary<object, (float expiry, object parameter)>)statusHandlers.GetValue(status);
            float expiry = now;
            foreach(var handler in handlers) {
                if(handler.Key is SpellCastLightning spell && spell.id == "Lightning" && spell.imbue == null &&
                   spell.spellCaster?.mana?.creature == source && handler.Value.expiry - now <= MaxDuration)
                    expiry = Math.Max(expiry, handler.Value.expiry);
            }
            return expiry;
        }

        internal static void Apply(Creature creature, LightningStunPacket packet) {
            if(creature == null || !creature.initialized || creature.isPlayer || creature.isKilled ||
               creature.brain == null || creature.brain.instance == null || StatusManager.Instance == null) return;
            if(Catalog.GetData<StatusData>(StatusId, false) is StatusDataElectrocute status)
                creature.Inflict(status, (packet.casterId, packet.avatarGeneration), packet.duration);
        }

        internal static void UpdateRemoteCaster(SpellCaster caster) {
            if(statusHandlers == null || !(caster.spellInstance is SpellCastLightning spell) ||
               spell.id != "Lightning" || spell.electrocuteStatusData?.id != StatusId) {
                caster.ManaUpdate();
                return;
            }

            var previousReplayStatus = replayStatus;
            var original = spell.electrocuteStatusData;
            replayStatus = original;
            spell.OnBoltHitColliderGroupEvent += suppressOwnerReplay;
            try {
                caster.ManaUpdate();
            } finally {
                spell.OnBoltHitColliderGroupEvent -= suppressOwnerReplay;
                spell.electrocuteStatusData = original;
                replayStatus = previousReplayStatus;
            }
        }

        private static void SuppressOwnerReplay(SpellCastLightning spell, ColliderGroup group, Vector3 position,
                Vector3 normal, Vector3 velocity, float intensity, ColliderGroup source, HashSet<ThunderEntity> seen) {
            // The visual replay rolls its own stun just after this callback.
            var creature = group.collisionHandler?.ragdollPart?.ragdoll?.creature;
            bool locallyOwned = creature != null && !creature.isPlayer &&
                creature.GetComponent<NetworkCreature>()?.IsSending() == true;
            spell.electrocuteStatusData = locallyOwned ? null : replayStatus;
        }
    }
}
