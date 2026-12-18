namespace AMP.Data {
    public class Defines {
        
        public static readonly string MOD_DEV_STATE    = "Beta";
        public static readonly string MOD_VERSION      = MOD_DEV_STATE + " 8";
        public static readonly string MOD_SUFFIX       = "-4";
        public static readonly string FULL_MOD_VERSION = MOD_VERSION + MOD_SUFFIX;
        public static readonly string MOD_NAME         = "AMP " + FULL_MOD_VERSION;
        
        // Only set for builds made with /p:AmpOfficial=true, every other build is treated as unofficial (fork / local build)
#if OFFICIAL_BUILD
        public static readonly bool   OFFICIAL_BUILD   = true;
#else
        public static readonly bool   OFFICIAL_BUILD   = false;
#endif
        public static readonly string OFFICIAL_MASTER_SERVER = "master.playamp.eu";
        public static readonly string OFFICIAL_COLOR   = "#3CDC64";
        // Rich text version for the UI, official builds get colored. FULL_MOD_VERSION is what gets sent to servers
        public static readonly string DISPLAY_VERSION  = OFFICIAL_BUILD ? $"<color={OFFICIAL_COLOR}>{FULL_MOD_VERSION}</color>" : FULL_MOD_VERSION;
        
        public static readonly string AMP           = "AMP";
        public static readonly string SERVER        = "Server";
        public static readonly string CLIENT        = "Client";
        public static readonly string WEB_INTERFACE = "Web";
        public static readonly string DISCORD_SDK   = "DiscordSDK";
        
        public static readonly uint   STEAM_APPID          = 629730;
        public static readonly uint   STEAM_APPID_SPACEWAR = 480;
        
        public static readonly int    MAX_PLAYERS   = 10;
    }
}
