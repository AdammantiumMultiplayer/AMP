using System;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.Network.Client.NetworkComponents;
using AMP.Network.Packets.Implementation;
using ThunderRoad;

namespace AMP.Network.Client {
    internal class NetworkLocalPlayer : NetworkCreature {

        internal static NetworkLocalPlayer Instance;
        private readonly FocusGravitySync focusGravity = new FocusGravitySync();

        protected void Awake() {
            creature = Player.currentCreature;

            Instance = this;

            //Log.Warn("INIT Local Player");

            RegisterEvents();
        }

        internal string leftTargetHandPoseId = "";
        internal string leftDefaultHandPoseId = "";
        internal string rightTargetHandPoseId = "";
        internal string rightDefaultHandPoseId = "";

        public override ManagedLoops EnabledManagedLoops => ManagedLoops.FixedUpdate;

        internal override bool IsSending() {
            return true;
        }

        #region Register Events
        private bool registeredEvents = false;


        internal new void RegisterEvents() {
            if(registeredEvents) return;
            
            foreach (Wearable w in creature.equipment.wearableSlots) {
                w.OnItemEquippedEvent += W_OnItemEquippedEvent;
            }

            creature.OnHealEvent   += Creature_OnHealEvent;
            creature.OnDamageEvent += Creature_OnDamageEvent;
            creature.OnKillEvent   += Creature_OnKillEvent;
            creature.OnResurrectEvent += Creature_OnResurrectEvent;

            //Player.currentCreature.handLeft.caster.magicSource.GetComponentInChildren<Trigger>().callBack += (other, enter) => { Log.Warn(Player.currentCreature.handLeft.caster.spellInstance); };
            //Player.currentCreature.handRight.caster.magicSource.GetComponentInChildren<Trigger>().callBack += (other, enter) => { Log.Warn(Player.currentCreature.handRight.caster.spellInstance); };
            //Player.currentCreature.handLeft.caster.spellInstance

            RegisterGrabEvents();

            registeredEvents = true;
        }
        #endregion

        #region Unregister Events
        public override void ManagedOnDisable() {
            Destroy(this);
            UnregisterEvents();
        }

        internal new void UnregisterEvents() {
            if(FocusGravitySync.Available) focusGravity.Detach();
            if(!registeredEvents) return;
            
            foreach (Wearable w in creature.equipment.wearableSlots) {
                w.OnItemEquippedEvent -= W_OnItemEquippedEvent;
            }

            creature.OnHealEvent   -= Creature_OnHealEvent;
            creature.OnDamageEvent -= Creature_OnDamageEvent;
            creature.OnKillEvent   -= Creature_OnKillEvent;
            creature.OnResurrectEvent -= Creature_OnResurrectEvent;

            UnregisterGrabEvents();

            registeredEvents = false;
        }
        #endregion

        internal void TrackFocusGravity(Side side) {
            if(FocusGravitySync.Available) focusGravity.Track(creature?.GetHand(side)?.caster);
        }

        #region Wearable Events
        private void W_OnItemEquippedEvent(Item item) {
            var player = ModManager.clientSync?.syncData.myPlayerData;
            if(creature == null || creature != Player.currentCreature || player?.creature != creature ||
               ModManager.clientInstance?.netclient == null) return;

            CreatureEquipment.Read(player);
            new PlayerEquipmentPacket(player).SendToServerReliable();
        }
        #endregion

        #region Creature Events
        private void Creature_OnHealEvent(float heal, Creature healer, EventTime eventTime) {
            SendHealthPacket();
        }

        private void Creature_OnDamageEvent(CollisionInstance collisionInstance, EventTime eventTime) {
            var player = ModManager.clientSync?.syncData.myPlayerData;
            if(creature == null || creature != Player.currentCreature || player?.creature != creature) return;
            // A spell of another player we only run for the visuals, the caster reports the hit and we get the damage from it
            if(collisionInstance.IsDoneByRemotePlayerSpell() && !creature.isKilled) {
                float lastHealth = player.health; // Health ratio we sent last
                if(lastHealth > 0) creature.currentHealth = lastHealth * creature.maxHealth;
                return;
            }

            SendHealthPacket();
        }

        private void Creature_OnKillEvent(CollisionInstance collisionInstance, EventTime eventTime) {
            if(eventTime == EventTime.OnStart) return;
            SendHealthPacket();
        }

        private void Creature_OnResurrectEvent(float health, Creature resurrector, EventTime eventTime) {
            var player = ModManager.clientSync?.syncData.myPlayerData;
            if(eventTime == EventTime.OnEnd && creature != null && player?.creature == creature) player.creature = null;
        }
        #endregion

        internal void SendHealthPacket() {
            var player = ModManager.clientSync?.syncData.myPlayerData;
            if(creature == null || creature != Player.currentCreature || player?.creature != creature ||
               ModManager.clientInstance?.netclient == null) return;

            if(creature.isKilled) {
                player.health = 0;
            } else {
                player.health = creature.currentHealth / creature.maxHealth;
            }
            
            new PlayerHealthSetPacket(player).SendToServerReliable();
        }

    }
}
