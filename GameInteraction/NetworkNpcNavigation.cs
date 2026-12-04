using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using AMP.Data;
using AMP.Logging;
using HarmonyLib;
using ThunderRoad;
using UnityEngine;
using UnityEngine.AI;

namespace AMP.GameInteraction {
    internal static class NetworkNpcNavigation {
        private const string PatchId = "amp.npc-navigation";
        private static readonly ConditionalWeakTable<NavMeshAgent, NavigationState> agents =
            new ConditionalWeakTable<NavMeshAgent, NavigationState>();
        private static Transform replicaRoot;

        internal static Transform ReplicaRoot {
            get {
                if(replicaRoot == null) {
                    replicaRoot = new GameObject("AMP NPC replicas").transform;
                    replicaRoot.SetParent(ModManager.instance.transform, false);
                }
                return replicaRoot;
            }
        }

        internal static void Initialize() {
            try {
                InstallPatches();
            } catch(Exception e) {
                Log.Err(Defines.AMP, $"Could not install NPC navigation guards. {e}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallPatches() {
            var harmony = new Harmony(PatchId);
            var transpiler = new HarmonyMethod(typeof(NetworkNpcNavigation), nameof(GuardAgentWrites));
            var targets = new[] {
                AccessTools.DeclaredMethod(typeof(Creature), "UpdateLocomotionAnimation"),
                AccessTools.DeclaredMethod(typeof(Brain), "OnRagdollStateChange"),
                AccessTools.DeclaredMethod(typeof(Brain), nameof(Brain.Load)),
                AccessTools.EnumeratorMoveNext(AccessTools.DeclaredMethod(typeof(Brain), nameof(Brain.LoadCoroutine)))
            };
            try {
                foreach(var target in targets) harmony.Patch(target, transpiler: transpiler);
                harmony.Patch(AccessTools.DeclaredMethod(typeof(BrainData), nameof(BrainData.Start)),
                    prefix: new HarmonyMethod(typeof(NetworkNpcNavigation), nameof(CanStartBrain)));
            } catch {
                harmony.UnpatchAll(PatchId);
                throw;
            }
        }

        private static IEnumerable<CodeInstruction> GuardAgentWrites(IEnumerable<CodeInstruction> instructions, MethodBase original) {
            var setter = AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled));
            var replacement = AccessTools.DeclaredMethod(typeof(NetworkNpcNavigation), nameof(SetEnabled));
            var code = instructions.ToList();
            var write = code.SingleOrDefault(instruction => instruction.Calls(setter));
            if(write == null) throw new InvalidOperationException($"Missing agent toggle in {original}.");
            write.opcode = OpCodes.Call;
            write.operand = replacement;
            return code;
        }

        internal static void SetAuthority(Brain brain, bool canNavigate) {
            if(brain == null || brain.navMeshAgent == null) return;
            var agent = brain.navMeshAgent;
            agents.GetValue(agent, _ => new NavigationState()).CanNavigate = canNavigate;
            if(!canNavigate) {
                if(agent.enabled) agent.enabled = false;
                brain.onNavmesh = false;
            }
        }

        internal static void Forget(Brain brain) {
            if(brain != null && brain.navMeshAgent != null) agents.Remove(brain.navMeshAgent);
        }

        private static bool CanStartBrain(BrainData __instance) {
            return CanNavigate(__instance.creature?.brain?.navMeshAgent);
        }

        private static void SetEnabled(Behaviour component, bool enabled) {
            if(!enabled || !(component is NavMeshAgent agent) || CanNavigate(agent)) component.enabled = enabled;
        }

        private static bool CanNavigate(NavMeshAgent agent) {
            if(agent == null) return true;
            if(agents.TryGetValue(agent, out var state)) return state.CanNavigate;
            return replicaRoot == null || agent.transform.parent != replicaRoot;
        }

        private sealed class NavigationState {
            public bool CanNavigate;
        }
    }
}
