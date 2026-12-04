using AMP.Data;
using AMP.Events;
using AMP.Logging;
using AMP.Network.Client;
using AMP.Network.Data;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.PLAYER_HEALTH_CHANGE)]
    public class PlayerHealthChangePacket : AMPPacket {
        [SyncedVar]       public int   ClientId;
        [SyncedVar(true)] public float change;
        [SyncedVar]       public bool  doneByPlayer;
        [SyncedVar(true)] public Vector3 pushbackForce;
        [SyncedVar]       public int   targetAvatarGeneration;

        public PlayerHealthChangePacket() { }

        public PlayerHealthChangePacket(int ClientId, float change, Vector3 pushbackForce, bool doneByPlayer = false) {
            this.ClientId      = ClientId;
            this.change        = change;
            this.doneByPlayer  = doneByPlayer;
            this.pushbackForce = pushbackForce;
        }

        public override bool ProcessClient(NetamiteClient client) {
            if(ClientId == client.ClientId) {
                var sync = ModManager.clientSync;
                Dispatcher.Enqueue(() => {
                    if(sync == null || ModManager.clientSync != sync) return;
                    var player = sync.syncData.myPlayerData;
                    Creature creature = player.creature;
                    if(!player.HasAvatar(targetAvatarGeneration) || creature == null || creature != Player.currentCreature ||
                       !creature.initialized || creature.isKilled) return;
                    if(change > 0) {
                        creature.Heal(change);
                    } else {
                        float previousHealth = creature.currentHealth;
                        ApplyHit(creature);
                        Log.Debug(Defines.AMP, $"Received {change} damage. Health {previousHealth} -> {creature.currentHealth}.");
                    }
                });
            }
            return true;
        }
        
        protected virtual void ApplyHit(Creature creature) {
            if(Player.invincibility) {
                creature.currentHealth -= Math.Abs(change);
                try {
                    if(creature.currentHealth <= 0) creature.Kill();
                } catch(NullReferenceException) { }
                NetworkLocalPlayer.Instance.SendHealthPacket();
            } else {
                creature.Damage(Math.Abs(change));
            }
            creature.AddForce(pushbackForce, ForceMode.Impulse);
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(!ModManager.safeFile.hostingSettings.pvpEnable) return true;
            float multiplier = client.GetDamageMultiplicator();
            if(multiplier <= 0f) return true;
            return RelayToAvatar(server, client, multiplier, applyPlayerPushback: true);
        }

        protected bool RelayToAvatar(NetamiteServer server, ClientData client, float multiplier, bool applyPlayerPushback) {
            ClientData target = ModManager.serverInstance.GetClientById(ClientId);
            if(target == null) return true;
            var player = target.player;
            lock(player) {
                if(!player.HasAvatar(targetAvatarGeneration)) return true;
                if(change < 0) {
                    change *= multiplier;
                    if(change >= 0) return true;
                    if(applyPlayerPushback) pushbackForce = client.ApplyPushbackMultiplicator(pushbackForce);
                    player.lastDamager = doneByPlayer ? client : null;
                    ServerEvents.InvokeOnPlayerDamaged(target, change, player.lastDamager);
                }
                server.SendTo(ClientId, this);
            }
            return true;
        }
    }
}
