using AMP.Network.Data;
using System.Runtime.CompilerServices;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using ThunderRoad;
using ThunderRoad.Skill.Spell;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.MADLU_FOCUS)]
    public class MadluFocusPacket : AMPPacket {
        public enum FocusKind : byte { None, Fire, Gravity, Lightning }

        [SyncedVar] public int playerId;
        [SyncedVar] public int avatarGeneration;
        [SyncedVar] public Side side;
        [SyncedVar] public FocusKind focus;
        [SyncedVar] public bool impact;
        [SyncedVar] public Vector3 position;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static FocusKind GetFocus(SpellCaster caster) {
            if(caster?.isFiring != true || !(caster.spellInstance is SpellCastCharge spell) || !spell.overcharged)
                return FocusKind.None;
            switch(spell.id) {
                case "Fire": return FocusKind.Fire;
                case "Gravity": return FocusKind.Gravity;
                case "Lightning": return FocusKind.Lightning;
                default: return FocusKind.None;
            }
        }

        internal bool IsValid() {
            return (side == Side.Left || side == Side.Right) && focus <= FocusKind.Lightning &&
                (!impact || (focus == FocusKind.Fire && MadluItemStatePacket.IsFinite(position)));
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(!IsValid() || playerId == client.ClientId) return true;
            ModManager.clientSync?.QueueAvatarUpdate(playerId, avatarGeneration, player => {
                if(impact) {
                    var effect = Catalog.GetData<SkillData>("RemoteDetonation", false) as SkillRemoteDetonation;
                    effect?.explosionEffectData?.Spawn(position, Quaternion.identity)?.Play();
                } else if(side == Side.Left) player.madluFocusLeft = focus;
                else player.madluFocusRight = focus;
            });
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(!IsValid()) return true;
            var player = client.player;
            lock(player) {
                if(!player.HasAvatar(avatarGeneration)) return true;
                playerId = client.ClientId;
                if(!impact) {
                    if(side == Side.Left) player.madluFocusLeft = focus;
                    else player.madluFocusRight = focus;
                }
                server.SendToAllExcept(this, client.ClientId);
            }
            return true;
        }
    }
}
