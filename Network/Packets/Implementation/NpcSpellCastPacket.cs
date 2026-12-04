using AMP.Network.Data;
using AMP.Network.Data.Sync;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    internal enum NpcSpellPhase : byte {
        Charge,
        Release,
        Stop
    }

    [PacketDefinition((byte) PacketType.NPC_SPELL_CAST)]
    internal class NpcSpellCastPacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public Side hand;
        [SyncedVar] public long castId;
        [SyncedVar] public string spellId;
        [SyncedVar] public NpcSpellPhase phase;
        [SyncedVar(true)] public float charge;
        [SyncedVar] public Vector3 position;
        [SyncedVar(true)] public Vector3 direction;

        public NpcSpellCastPacket() { }

        internal NpcSpellCastPacket Stopped() {
            return new NpcSpellCastPacket {
                creatureId = creatureId, hand = hand, castId = castId, spellId = spellId, phase = NpcSpellPhase.Stop
            };
        }

        internal bool ApplyTo(CreatureNetworkData npc) {
            var active = npc.GetSpellCast(hand);
            if(phase == NpcSpellPhase.Charge) {
                if(active != null && castId < active.castId) return false;
                npc.SetSpellCast(hand, this);
            } else {
                if(active == null || castId != active.castId || spellId != active.spellId) return false;
                npc.SetSpellCast(hand, null);
            }
            return true;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryGetValue(creatureId, out var npc) ||
                   npc.clientsideId > 0 || npc.health <= 0f || !ApplyTo(npc)) return;
                npc.networkCreature?.ShowNpcSpell(this);
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || (hand != Side.Left && hand != Side.Right) || castId <= 0 ||
               string.IsNullOrEmpty(spellId) || phase > NpcSpellPhase.Stop ||
               !(charge >= 0f && charge <= 1f) || !IsFinite(position) || !IsFinite(direction) ||
               !session.creatures.TryGetValue(creatureId, out var npc)) return true;
            lock(npc) {
                if(npc.health <= 0f || !session.creature_owner.TryGetValue(creatureId, out int owner) ||
                   owner != client.ClientId || !ApplyTo(npc)) return true;
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }

        internal static bool IsFinite(Vector3 value) {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value) {
            return !float.IsInfinity(value) && !float.IsNaN(value);
        }
    }
}
