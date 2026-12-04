using AMP.Data;
using AMP.Logging;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.NPC_LIGHTNING_BOLT)]
    public class NpcLightningBoltPacket : AMPPacket {
        [SyncedVar] public int creatureId;
        [SyncedVar] public Side hand;
        [SyncedVar] public string spellId;
        [SyncedVar] public int sequence;
        [SyncedVar] public Vector3 origin;
        [SyncedVar] public Vector3 hit;

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            var session = ModManager.serverInstance;
            if(session == null || (hand != Side.Left && hand != Side.Right) || string.IsNullOrEmpty(spellId) ||
               sequence <= 0 || !IsFinite(origin) || !IsFinite(hit) ||
               !session.creatures.TryGetValue(creatureId, out var npc)) return true;
            lock(npc) {
                if(!session.creature_owner.TryGetValue(creatureId, out int owner) || owner != client.ClientId) return true;
                server.SendReliableToAllExcept(this, client.ClientId);
            }
            return true;
        }

        public override bool ProcessClient(NetamiteClient client) {
            var sync = ModManager.clientSync;
            if(sync == null) return true;
            Dispatcher.Enqueue(() => {
                if(ModManager.clientSync != sync || !sync.syncData.creatures.TryGetValue(creatureId, out var npc) ||
                   npc.clientsideId > 0) return;
                var spell = Catalog.GetData<SpellData>(spellId, false) as SpellCastLightning;
                if(spell?.boltEffectData == null) return;
                SpellCastLightning.PlayBolt(spell.boltEffectData, sourcePos: origin, targetPos: hit);
                npc.networkCreature?.RecordLightningBolt(hand);
                LogBolt();
            });
            return true;
        }

        internal void LogBolt() {
            Log.Debug(Defines.CLIENT, $"NPC {creatureId} lightning {hand} bolt {sequence} hit {hit.ToString("F2")}.");
        }

        internal static bool IsFinite(Vector3 value) {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        internal static bool IsFinite(float value) {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
