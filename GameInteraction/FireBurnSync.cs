using AMP.Extension;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using ThunderRoad;
using ThunderRoad.Skill.Spell;

namespace AMP.GameInteraction {
    internal static class FireBurnSync {
        private const string IgnitionId = "Ignition";
        private const string BurningId = "Burning";

        internal static void Track(SpellCaster caster) {
            if(!(caster?.spellInstance is SpellCastProjectile spell)) return;
            spell.OnFireballHitEvent -= ReportHit;
            spell.OnFireballHitEvent += ReportHit;
        }

        private static void ReportHit(SpellCastProjectile spell, ItemMagicProjectile projectile, CollisionInstance hit, SpellCaster caster) {
            var sync = ModManager.clientSync;
            var player = sync?.syncData.myPlayerData;
            var source = caster?.mana?.creature;
            if(ModManager.clientInstance?.allowTransmission != true || player == null || !player.HasAvatar(player.avatarGeneration) ||
               source == null || source != player.creature || source != Player.currentCreature ||
               spell.id != "Fire" || spell.imbue != null || LevelInfo.IsLoading() ||
               !source.TryGetSkill<SkillBurning>(IgnitionId, out var ignition) ||
               !(ignition.statusEffect is StatusDataBurning) || ignition.statusEffect.id != BurningId ||
               !FireBurnPacket.IsValidHeat(ignition.heatTransfer)) return;

            // Ignition skips hits on its configured armor materials.
            var blockedMaterials = ignition.ignitionBlockedMaterials;
            if(blockedMaterials != null && (hit.targetMaterial == null || blockedMaterials.Contains(hit.targetMaterial.id))) return;
            var creature = hit.targetColliderGroup?.collisionHandler?.ragdollPart?.ragdoll?.creature;
            if(creature == null || !creature.initialized || creature.isPlayer || creature.isKilled) return;
            var target = creature.GetComponent<NetworkCreature>()?.creatureNetworkData;
            if(target == null || target.networkedId <= 0 || target.creature != creature || target.awaitingDespawn || target.isSpawning ||
               sync.syncData.owningCreatures.Contains(target.networkedId) ||
               !sync.syncData.creatures.TryGetValue(target.networkedId, out var tracked) || tracked != target) return;

            new FireBurnPacket {
                targetId = target.networkedId,
                avatarGeneration = player.avatarGeneration,
                heat = ignition.heatTransfer
            }.SendToServerReliable();
        }

        internal static void Apply(Creature creature, float heat) {
            if(creature == null || !creature.initialized || creature.isPlayer || creature.isKilled ||
               creature.brain == null || creature.brain.instance == null || creature.ragdoll == null || StatusManager.Instance == null) return;
            if(Catalog.GetData<SkillData>(IgnitionId, false) is SkillBurning ignition &&
               ignition.statusEffect is StatusDataBurning burning && burning.id == BurningId) {
                creature.Inflict(burning, ignition, float.PositiveInfinity, heat);
            }
        }
    }
}
