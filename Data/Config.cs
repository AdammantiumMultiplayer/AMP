using System.Collections.Generic;
using ThunderRoad;

namespace AMP.Data {
    public static class Config {

        public const long DISCORD_APP_ID = 1005583334392471583;


        public static readonly ItemData.Type[] ignoredTypes = {
            ItemData.Type.Body,
            ItemData.Type.Spell,
            //ItemData.Type.Prop,
            ItemData.Type.Wardrobe
        };

        public static readonly string[] ignoredItems = {
            "inventorybag"
        };

        public static readonly RagdollPart.Type[] playerRagdollTypesToFreeze = {
            RagdollPart.Type.LeftArm,
            RagdollPart.Type.LeftHand,

            RagdollPart.Type.RightArm,
            RagdollPart.Type.RightHand
        };

        public static readonly Dictionary<ItemData.Type, string> itemCategoryReplacement = new Dictionary<ItemData.Type, string>() {
            { ItemData.Type.Shield, "ShieldRound" },
            { ItemData.Type.Food,   "FoodApple" },

            { ItemData.Type.Misc,   "SwordShortCommon" } // Others
        };

        public static readonly Dictionary<string, string> itemNameReplacement = new Dictionary<string, string>() {
            { "dagger",   "DaggerCommon"        },
            { "knife",    "DaggerSkinning"      },
            { "pickaxe",  "ToolPickaxe"         },
            { "axe",      "AxeShortCommon"      },
            { "spear",    "SpearBoar"           },
            { "hammer",   "MaceShortBlacksmith" },
            { "crossbow", "BowCommon"           },
            { "bolt",     "Arrow"               },
            { "bullet",   "Arrow"               },
            { "staff",    "StaffDruid"          },
            { "shield",   "ShieldRound"         },
            { "potion",   "PotionHealth"        },
            { "food",     "FoodApple"           },
            { "maul",     "MaceLongMaul"        },
            { "mace",     "MaceShortFlanged"    },
            { "torch",    "Torch"               },
            { "lamp",     "Torch"               },
            { "sickle",   "ToolSickle"          },
        };

        public static readonly Dictionary<string, string> wardrobeNameReplacement = new Dictionary<string, string>() {
            { "shirt",    "ApparelShirt04"         },
            { "pants",    "ApparelCivilianLegs"    },
            { "boots",    "ApparelSoldierBoots"    },
            { "chest",    "ApparelSoldierJacket"   },
            { "helmet",   "ApparelSoldierHelmet"   },
            { "hood",     "ApparelBattlemageCloak" },
        };
		
        // Spell id used when a synced spell isn't found locally (e.g. mod not installed)
        public const string FALLBACK_SPELL_ID = "Gravity";

        public static int BASE_TICK_RATE = 10;
        public static int PLAYER_TICK_RATE = 10;

        public const float MOVEMENT_TIME = 1.0f; // 1.05 to compensate for lag
        public static float MOVEMENT_DELTA_TIME {
            get { return MOVEMENT_TIME / BASE_TICK_RATE; }
        }
        public static float PLAYER_MOVEMENT_DELTA_TIME {
            get { return MOVEMENT_TIME / PLAYER_TICK_RATE; }
        }

        public const long NET_COMP_DISABLE_DELAY = 1000; // Time in milliseconds on how long there is no packet to disable the smoothing on that item

        // Debug: Shows a sphere (ragdoll state) and a cube (ownership) above every synced NPC, see CreatureDebugIndicator for the colors
        public static bool SHOW_CREATURE_DEBUG_INDICATOR = false;
        public static bool LOG_RAGDOLL_DEBUGGING = false;
        
        // Assume the item is the same if they are the same if they are not that much apart
        public const float SMALL_ITEM_CLONE_MAX_DISTANCE = 0.1f; //~10cm
        public const float MEDIUM_ITEM_CLONE_MAX_DISTANCE = 0.5f; //~50cm
        public const float BIG_ITEM_CLONE_MAX_DISTANCE = 2f; //~2m

        // Min distance for a ragdoll to move (in sum for every bone)
        public const float REQUIRED_RAGDOLL_MOVE_DISTANCE = 0.1f ; // ~10cm

        // Min rotation of a single ragdoll bone before the ragdoll is updated (so turning a hand in place gets synced as well)
        public const float REQUIRED_RAGDOLL_ROTATION_DISTANCE = 5f; // ~5°

        // Min distance a item needs to move before its position is updated
        public const float REQUIRED_MOVE_DISTANCE = 0.05f; // ~5cm

        // Min distance a player needs to move before its position is updated
        public const float REQUIRED_PLAYER_MOVE_DISTANCE = 0.05f; // ~5cm

        // Min distance a item needs to rotate before its position is updated
        public const float REQUIRED_ROTATION_DISTANCE = 2f; // ~2°

        // Min change in a finger close weight before the hand pose is resent
        public const float REQUIRED_HAND_POSE_CHANGE = 0.02f;

        public static bool PLAYER_FULL_BODY_SYNCING = true;

        // When loading into a level the server already has items for (another player loaded it first), despawn all items of our own copy of the level,
        // so only the items of the first player get synced. Otherwise the level items get matched by position, which can double them up.
        // Items of the local player (held, equipped, in a quiver) are kept.
        public static bool DESPAWN_LOCAL_ITEMS_ON_LEVEL_LOAD = false;
        
        public const float SHORT_WAIT_DELAY = 0.01f;
        public const float LONG_WAIT_DELAY = 0.05f;

        public const int       LATENCY_COMP_ADDITION = 0; // 1000 / TICK_RATE;
        public const float MAX_LATENCY_COMP_FACTOR   = 0.75f;

        public const float REQUIRED_DAMAGE_FOR_CREATURE_TRANSFER = 0.01f; // 1% of max health
        internal const float CREATURE_DAMAGE_TRANSFER_COOLDOWN = 1f;

        // Ragdoll synced NPCs (not owned by us): Move the parts by setting their velocity in the physics step, instead of placing them as kinematic parts.
        // Makes them react to hits and get pulled back into the synced pose afterwards. Falls back to placing them, if the parts don't follow the pose.
        public static float RAGDOLL_PHYSICS_RESPONSIVENESS = 15f;   // How hard the parts get pulled into the pose, lower is floppier, higher is stiffer (keep below 1 / fixedDeltaTime)
        public static float RAGDOLL_PHYSICS_MAX_SPEED = 30f;   // Max velocity in m/s a part gets driven with
        public static float RAGDOLL_PHYSICS_SNAP_DISTANCE = 1.5f;  // Parts further away from their synced position get placed directly (spawn, teleport, lag)
        public static float RAGDOLL_PHYSICS_MAX_ERROR = 0.25f; // Average distance in m the parts may be off for 2 seconds, before falling back to placing them
        // Only NPCs closer than this to the local player get driven with physics, the ones further away get their parts placed (kinematic, way cheaper for the physics)
        public static float RAGDOLL_PHYSICS_DISTANCE = 8f;
        public static float RAGDOLL_PHYSICS_DISTANCE_MARGIN = 2f; // They switch back only once they are this much further away, so they don't flip between both at the border

        // Other players: Arms and hands are driven with physics (so their attacks can be blocked), the rest of the body is placed (kinematic)
        public static float PLAYER_PHYSICS_RESPONSIVENESS = 12f;  // How hard the arms get pulled into the synced pose, lower lets a block hold them back more
        public static float PLAYER_PHYSICS_MAX_SPEED = 12f;       // Max speed in m/s the arms get driven with, limits how hard a blocked swing pushes through
        public static float PLAYER_PHYSICS_MAX_DEPENETRATION = 1f; // Max speed in m/s overlapping parts / held items get pushed apart with, Unitys default (10) shoves the other weapon away

        // When a NPC switches from the synced ragdoll back to its animation, blend from the last shown pose to the animation over this time (seconds),
        // otherwise the body snaps to the animation, which was running unseen in the meantime
        public static float RAGDOLL_TO_ANIMATION_BLEND_TIME = 0.4f;
    }
}
