using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using HarmonyLib;
using ThunderRoad;

namespace AMP.GameInteraction {
    internal static class NpcDamageSync {
        internal static bool UsesServerHealth { get; private set; }

        internal static void Initialize() {
            try {
                InstallPatch();
                UsesServerHealth = true;
            } catch(Exception e) {
                Log.Err(Defines.AMP, $"Could not install NPC damage hook. {e}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallPatch() {
            var target = AccessTools.DeclaredMethod(typeof(Creature), nameof(Creature.Damage), new[] { typeof(CollisionInstance) });
            new Harmony("amp.npc-damage").Patch(target,
                transpiler: new HarmonyMethod(typeof(NpcDamageSync), nameof(RouteDamage)));
        }

        private static IEnumerable<CodeInstruction> RouteDamage(IEnumerable<CodeInstruction> instructions) {
            var multiplier = AccessTools.DeclaredMethod(typeof(Creature), nameof(Creature.GetDamageMultiplier));
            var code = instructions.ToList();
            int index = code.FindIndex(instruction => instruction.Calls(multiplier));
            if(index < 0 || index + 1 >= code.Count || code[index + 1].opcode != OpCodes.Mul) {
                throw new InvalidOperationException("Could not locate the NPC health deduction.");
            }

            // Take the final damage after the game's multipliers, before it changes health or kills the NPC.
            code.InsertRange(index + 2, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1),
                CodeInstruction.Call(typeof(NpcDamageSync), nameof(ReportDamage))
            });
            return code;
        }

        private static float ReportDamage(float damage, Creature target, CollisionInstance collision) {
            if(!(damage > 0f) || target.isPlayer || ModManager.clientSync == null ||
               ModManager.clientInstance?.allowTransmission != true) return damage;
            var npc = target.GetComponent<NetworkCreature>();
            if(npc?.creatureNetworkData?.networkedId > 0) {
                SendDamage(npc, collision, damage, float.IsPositiveInfinity(damage));
                return 0f;
            }
            return damage;
        }

        internal static bool SendDamage(NetworkCreature target, CollisionInstance collision, float damage, bool forceDeath = false) {
            var handler = collision?.sourceColliderGroup?.collisionHandler;
            var item = handler?.item;
            var itemSync = item != null ? item.GetComponent<NetworkItem>() : null;
            var reporter = FromCreature(collision?.casterHand?.mana?.creature);
            if(!reporter.HasValue && itemSync?.itemNetworkData?.networkedId > 0) {
                reporter = new Reporter(NpcDamageSource.Item, itemSync.itemNetworkData.networkedId, itemSync.IsSending());
            }

            reporter = reporter ?? FromCreature(item?.lastHandler?.creature) ??
                FromCreature(handler?.ragdollPart?.ragdoll?.creature);
            return SendChange(target, reporter, forceDeath ? 0f : -damage, forceDeath, collision);
        }

        internal static void SendHealing(NetworkCreature target, Creature healer, float heal) {
            SendChange(target, FromCreature(healer), heal, forceDeath: false);
        }

        private static Reporter? FromCreature(Creature creature) {
            if(creature == null) return null;
            if(creature.isPlayer) {
                var client = ModManager.clientInstance?.netclient;
                if(client != null) return new Reporter(NpcDamageSource.Player, client.ClientId, true);
            }
            var network = creature.GetComponent<NetworkCreature>();
            if(network is NetworkPlayerCreature player && player.playerNetworkData != null) {
                return new Reporter(NpcDamageSource.Player, player.playerNetworkData.clientId, false);
            }
            if(network?.creatureNetworkData?.networkedId > 0) {
                return new Reporter(NpcDamageSource.Creature, network.creatureNetworkData.networkedId, network.IsSending());
            }
            return null;
        }

        private static bool SendChange(NetworkCreature target, Reporter? source, float change, bool forceDeath, CollisionInstance collision = null) {
            var sync = ModManager.clientSync;
            if(sync == null || ModManager.clientInstance?.allowTransmission != true) return false;
            var reporter = source ?? new Reporter(NpcDamageSource.TargetOwner, target.creatureNetworkData.networkedId, target.IsSending());
            if(!reporter.IsLocal) return false;
            if(!forceDeath && !target.creatureNetworkData.TryRecordDamageContact(collision)) return false;

            new CreatureHealthChangePacket(target.creatureNetworkData.networkedId, change) {
                sequence = ++sync.syncData.npcHealthChangeSequence,
                source = reporter.Kind,
                sourceId = reporter.Id,
                forceDeath = forceDeath
            }.SendToServerReliable();
            return true;
        }

        private readonly struct Reporter {
            internal readonly NpcDamageSource Kind;
            internal readonly int Id;
            internal readonly bool IsLocal;

            internal Reporter(NpcDamageSource kind, int id, bool isLocal) {
                Kind = kind;
                Id = id;
                IsLocal = isLocal;
            }
        }
    }
}
