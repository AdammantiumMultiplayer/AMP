namespace AMP.Network.Packets {
    public enum PacketType : byte {
        UNKNOWN                     =   0,

        // First 10 values are reserved for Netamite

        PLAYER_DATA                 =  10,
        PLAYER_POSITION,
        PLAYER_EQUIPMENT,
        PLAYER_RAGDOLL,
        PLAYER_HEALTH_SET,
        PLAYER_HEALTH_CHANGE,
        PLAYER_TELEPORT,
        PLAYER_DESPAWN,

        ITEM_SPAWN                  =  20,
        ITEM_DESPAWN,
        ITEM_POSITION,
        ITEM_OWNER,
        ITEM_SNAPPING_SNAP,
        ITEM_SNAPPING_UNSNAP,
        ITEM_IMBUE,
        ITEM_BREAK,
        ITEM_SLIDE, // Reserved for the old slide packet.
        ITEM_BOW_STRING,
        ITEM_PENETRATION            =  30,
        ITEM_HELD_STAB              =  31,
        FIRE_STAFF_PROJECTILE_SPAWN  =  32,
        ITEM_ACTIVATION             =  33,
        ITEM_SHOP_STATE             =  34,

        PREPARE_LEVEL_CHANGE        =  40,
        DO_LEVEL_CHANGE,
        CLEAR_DATA,
        NAMETAG_VISIBILITY,
        CHANGE_FACTION,
        BOOK_AVAILABILITY,
        CRYSTALHUNT_SYNC,

        CREATURE_SPAWN              =  50,
        CREATURE_POSITION,
        CREATURE_HEALTH_SET,
        CREATURE_HEALTH_CHANGE,
        CREATURE_DESPAWN,
        CREATURE_PLAY_ANIMATION,
        CREATURE_RAGDOLL,
        CREATURE_SLICE,
        CREATURE_OWNER,
        CREATURE_HAND_FINGERS,
        CREATURE_WAYPOINTS,
        CREATURE_FOLLOW,
        CREATURE_HAND_POSE,
        CREATURE_STANCE,
        CREATURE_TARGET             =  64,

        ENTITY_SPAWN                =  70,
        ENTITY_STATE,
        ENTITY_POSITION,
        DALGARIAN_DOOR_STATE        =  74,


        MAGIC_SET                   = 100,
        MAGIC_CHARGE,
        METEOR_IMPACT,
        FOCUS_GRAVITY_PUSH          = 104,
        LIGHTNING_STUN              = 105,

        MOD_LIST                    = 110,
        NPC_GRAVITY_PLAYER_PUSH     = 113,
        
        MODERATION_PERMISSION_LEVEL = 120,
        MODERATION_VOTE_KICK,
        MODERATION_KICK,
        MODERATION_BAN,

        UI_PAPER_SHOW               = 130,
        UI_PAPER_CLOSE,
        UI_ACTION_BUTTON_PRESSED,

        SIZE_CHANGE                 = 240,
        
        SERVER_CHANGE               = 245,

        DISPLAY_TEXT                = 250,

        ALLOW_TRANSMISSION          = 251,
        PING                        = 252,

        SERVER_INFO                 = 253,
        SERVER_JOIN                 = 254,
        SERVER_STATUS_PING          = 255
    }
}
