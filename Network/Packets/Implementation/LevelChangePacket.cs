using AMP.Data;
using AMP.Events;
using AMP.Extension;
using AMP.GameInteraction;
using AMP.GameInteraction.Components;
using AMP.Logging;
using AMP.Network.Data;
using AMP.SupportFunctions;
using AMP.Threading;
using Netamite.Client.Definition;
using Netamite.Network.Packet;
using Netamite.Network.Packet.Attributes;
using Netamite.Server.Definition;
using System;
using System.Collections.Generic;
using ThunderRoad;
using UnityEngine;

namespace AMP.Network.Packets.Implementation {
    [PacketDefinition((byte) PacketType.DO_LEVEL_CHANGE)]
    public class LevelChangePacket : AMPPacket {
        [SyncedVar] public string    level = "";
        [SyncedVar] public string    mode = "";
        [SyncedVar] public string[]  options = new string[0];
        [SyncedVar] public EventTime eventTime = EventTime.OnEnd;

        public Dictionary<string, string> option_dict {
            get {
                Dictionary<string, string> result = new Dictionary<string, string>();

                if(options == null) return result;

                int i = 0;
                while(i < options.Length) {
                    result.Add(options[i++], options[i++]);
                }

                return result;
            }
        }

        public LevelChangePacket() { }

        public LevelChangePacket(string level, string mode) {
            this.level     = level;
            this.mode      = mode;
            this.options   = new string[0];
        }

        public LevelChangePacket(string levelName, string mode, string[] options) : this(levelName, mode) {
            this.options   = options;
        }

        public LevelChangePacket(string levelName, string mode, Dictionary<string, string> options) : this(levelName, mode) {
            this.options = new string[options.Count * 2];
            int i = 0;
            foreach(KeyValuePair<string, string> kvp in options) {
                this.options[i++] = kvp.Key;
                this.options[i++] = kvp.Value;
            }
        }

        public LevelChangePacket(string levelName, string mode, Dictionary<string, string> options, EventTime eventTime) : this(levelName, mode, options) {
            this.eventTime = eventTime;
        }

        public override bool ProcessClient(NetamiteClient client) {
            // Writeback data to client cache
            ModManager.clientSync.syncData.serverlevel = level;
            ModManager.clientSync.syncData.servermode = mode;
            ModManager.clientSync.syncData.serveroptions = option_dict;

            // Reads the loaded level from the game, so only on the main thread
            // Waits for a Crystal Hunt character swap, otherwise the level load would load the game mode at the same time
            Dispatcher.Enqueue(() => CrystalHuntSync.RunWhenReady(() => {
                string currentLevel = "";
                string currentMode = "";
                Dictionary<string, string> currentOptions = new Dictionary<string, string>();
                LevelInfo.ReadLevelInfo(out currentLevel, out currentMode, out currentOptions);

                if(    ! currentLevel.Equals(ModManager.clientSync.syncData.serverlevel, StringComparison.OrdinalIgnoreCase)
                    || ! LevelInfo.SameOptions(currentOptions, option_dict)
                    ) {
                    TextDisplay.ClearText();
                    LevelInfo.TryLoadLevel(ModManager.clientSync.syncData.serverlevel, LevelInfo.GetLocalMode(ModManager.clientSync.syncData.serverlevel, ModManager.clientSync.syncData.servermode), ModManager.clientSync.syncData.serveroptions);
                } else {
                    this.SendToServerReliable();
                }
            }));
            return true;
        }

        public override bool ProcessServer(NetamiteServer server, ClientData client) {
            if(!client.greeted) {
                if(eventTime == EventTime.OnEnd) {
                    ModManager.serverInstance.GreetPlayer(client, true);
                    ServerEvents.InvokeOnPlayerSpawned(client);
                }
                return true;
            }

            if(level == null) return true;
            if(mode == null) return true;

            if(level.Equals("characterselection", StringComparison.OrdinalIgnoreCase)) return true;

            if(eventTime == EventTime.OnStart && client._player != null) {
                var player = client.player;
                lock(player) {
                    if(player.RetireAvatar(player.avatarGeneration)) {
                        server.SendToAllExcept(new PlayerDespawnPacket(player), client.ClientId);
                    }
                }
            }
            if (!(
                   level.Equals(ModManager.serverInstance.currentLevel, StringComparison.OrdinalIgnoreCase)
                && LevelInfo.SameMode(mode, ModManager.serverInstance.currentMode)
                && LevelInfo.SameOptions(ModManager.serverInstance.currentOptions, option_dict)
                )) { // Player is the first to join that level

                if(!ModManager.safeFile.hostingSettings.allowMapChange && client.ClientId > 0) {
                    Log.Err(Defines.SERVER, $"{client.ClientName} tried changing level.");
                    client.Kick("Player tried to change level.");
                    return true;
                }
                if(level.ToLower().Equals("mainmenu")) {
                    Log.Err(Defines.SERVER, $"{client.ClientName} tried to load into MainMenu.");
                    client.Kick("Player tried to load into MainMenu.");
                    return true;
                }

                if(eventTime == EventTime.OnStart) {
                    Log.Info(Defines.SERVER, $"{client.ClientName} started to load level {level} with mode {mode}.");
                    server.SendToAllExcept(new PrepareLevelChangePacket(client.ClientName, level, mode), client.ClientId);
                    
                    ServerEvents.InvokeOnPlayerLevelLoading(client, level, mode, option_dict);

                    // Dont send that stuff if we dont have the seed yet
                    if (LevelInfo.SameOptions(ModManager.serverInstance.currentOptions, option_dict, true)) {
                        if(ModManager.safeFile.hostingSettings.announceMapChange) {
                            foreach (ClientData c in ModManager.serverInstance.Clients) {
                                client.LoadedLevel = false;
                                if (c.ClientId == client.ClientId) continue;
                                c.ShowText("level_change", $"{client.ClientName} is loading <color=#0099FF>{level}</color>.\n<color=#FF0000>Please stay in your level.</color>", Color.yellow, 240);
                            }
                        }
                        
                        if(ModManager.safeFile.hostingSettings.automaticMapChange) {
                            ModManager.serverInstance.ClearItemsAndCreatures();
                            server.SendToAll(new AllowTransmissionPacket(false));
                        }
                    }
                } else {
                    if (ModManager.safeFile.hostingSettings.automaticMapChange) {
                        ModManager.serverInstance.currentLevel = level;
                        ModManager.serverInstance.currentMode = mode;

                        ModManager.serverInstance.currentOptions = option_dict;

                        ModManager.serverInstance.ClearItemsAndCreatures();

                        server.SendToAllExcept(this, client.ClientId);
                        server.SendTo(client, new AllowTransmissionPacket(true));
                        
                        ServerEvents.InvokeOnLevelChange(level, mode, option_dict);
                    }

                    ServerEvents.InvokeOnPlayerLevelLoaded(client, level, mode, option_dict);
                    return true;
                }
            }

            if(eventTime == EventTime.OnEnd) {
                Log.Info(Defines.SERVER, $"{client.ClientName} loaded level {ModManager.serverInstance.currentLevel} with mode {ModManager.serverInstance.currentMode}.");
                ModManager.serverInstance.SendItemsAndCreatures(client); // If its the first player changing the level, this will send nothing other than the permission to start sending stuff
                client.LoadedLevel = true;
                ServerEvents.InvokeOnPlayerSpawned(client);
            }
            return true;
        }
    }
}
