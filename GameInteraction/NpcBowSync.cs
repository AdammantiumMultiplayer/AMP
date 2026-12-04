using AMP.Data;
using AMP.Extension;
using AMP.Logging;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Data.Sync;
using AMP.Network.Packets.Implementation;
using System.Linq;
using ThunderRoad;

namespace AMP.GameInteraction {
    internal static class NpcBowSync {
        internal static void OnBowFire(RagdollHand hand, BowString bow, Item arrow) {
            var sync = ModManager.clientSync;
            Creature shooter = hand?.creature;
            if(sync == null || ModManager.clientInstance?.allowTransmission != true || shooter == null ||
               shooter.isPlayer || bow == null || arrow == null) return;
            var npc = shooter.GetComponent<NetworkCreature>();
            if(npc == null || npc is NetworkPlayerCreature || !npc.IsSending() ||
               npc.creatureNetworkData.networkedId <= 0) return;

            // The NPC sets projectileSpeed in its arrow-removal callback, after OnBowFire.
            bow.onArrowRemoved += OnRemoved;
            void OnRemoved(Item released, bool fired) {
                bow.onArrowRemoved -= OnRemoved;
                if(!fired || released == null || released != arrow || ModManager.clientSync != sync ||
                   ModManager.clientInstance?.allowTransmission != true) return;
                int bowId = bow.item.GetComponent<NetworkItem>()?.itemNetworkData?.networkedId ?? 0;
                var shot = new NpcArrowShotPacket(npc.creatureNetworkData.networkedId, bowId, released);
                ItemNetworkData data = released.GetComponent<NetworkItem>()?.itemNetworkData ??
                    sync.syncData.items.Values.FirstOrDefault(item => item.clientsideItem == released && item.localSpawnTime == released.spawnTime);
                if(data == null) {
                    sync.SyncItemIfNotAlready(released, npcShot: shot);
                } else if(data.clientsideId > 0) {
                    data.pendingNpcShot = shot;
                    if(data.networkedId > 0) SendPendingShot(data);
                }
            }
        }

        internal static void SendPendingShot(ItemNetworkData data) {
            var shot = data.pendingNpcShot;
            if(shot == null) return;
            data.pendingNpcShot = null;
            if(data.clientsideId <= 0 || ModManager.clientInstance?.allowTransmission != true) return;
            shot.itemId = data.networkedId;
            shot.SendToServerReliable();
            Log.Debug(Defines.CLIENT, $"NPC {shot.creatureId} fired arrow {shot.itemId} from bow {shot.bowId}.");
        }
    }
}
