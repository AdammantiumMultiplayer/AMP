using AMP.Data;
using AMP.Logging;
using System;
using UnityEngine;
using UnityEngine.Networking;

namespace AMP.Web {
    /// <summary>
    /// All requests to the masterserver should go through here.
    ///
    /// Unofficial builds (everything not built with /p:AmpOfficial=true) are not allowed to talk to the official masterserver.
    /// This is not a security measure, anyone can change this code, it's just there so forks don't accidentally
    /// use the official infrastructure. If you are building your own version, set your own masterserver in the settings.
    /// </summary>
    public static class MasterServer {
        public static readonly string UNAVAILABLE_MESSAGE = "This is an unofficial AMP build.\nPlease set your own masterserver in the AMP settings to use this feature.";

        private static bool warned = false;

        /// <summary>
        /// The masterserver host that should be used, or null if no masterserver can be used with this build
        /// </summary>
        public static string Host {
            get {
                string host = ModManager.safeFile?.hostingSettings?.masterServerUrl;
                if(string.IsNullOrWhiteSpace(host)) host = Defines.OFFICIAL_MASTER_SERVER;
                host = host.Trim().TrimEnd('/');

                if(!Defines.OFFICIAL_BUILD && IsOfficialHost(host)) {
                    if(!warned) {
                        warned = true;
                        Log.Warn(Defines.AMP, $"Unofficial build: the official masterserver ({Defines.OFFICIAL_MASTER_SERVER}) is disabled. Set your own masterserver in the settings to use the serverlist, join codes and lobby hosting.");
                    }
                    return null;
                }
                return host;
            }
        }

        public static bool Available => Host != null;

        public static string BuildChannel => Defines.OFFICIAL_BUILD ? "official" : "unofficial";

        /// <summary>
        /// Creates a GET request to the masterserver, or null if no masterserver is available
        /// </summary>
        /// <param name="path">Path including query, without leading slash, e.g. "list.php"</param>
        public static UnityWebRequest Get(string path) {
            string host = Host;
            if(host == null) return null;
            return AddHeaders(UnityWebRequest.Get(BuildUrl(host, path)));
        }

        /// <summary>
        /// Creates a POST request to the masterserver, or null if no masterserver is available
        /// </summary>
        /// <param name="path">Path including query, without leading slash, e.g. "upload/playerlog.php"</param>
        public static UnityWebRequest Post(string path, WWWForm form) {
            string host = Host;
            if(host == null) return null;
            return AddHeaders(UnityWebRequest.Post(BuildUrl(host, path), form));
        }

        /// <summary>
        /// Adds the AMP version and build headers, so the server can tell official and unofficial builds apart
        /// </summary>
        public static UnityWebRequest AddHeaders(UnityWebRequest request) {
            request.SetRequestHeader("X-AMP-Version", Defines.FULL_MOD_VERSION);
            request.SetRequestHeader("X-AMP-Build", BuildChannel);
            return request;
        }

        public static string BuildUrl(string host, string path) {
            return $"https://{host}/{path.TrimStart('/')}";
        }

        private static bool IsOfficialHost(string host) {
            string h = host;
            int schemeIndex = h.IndexOf("://", StringComparison.Ordinal);
            if(schemeIndex >= 0) h = h.Substring(schemeIndex + 3);
            int slashIndex = h.IndexOf('/');
            if(slashIndex >= 0) h = h.Substring(0, slashIndex);
            int portIndex = h.IndexOf(':');
            if(portIndex >= 0) h = h.Substring(0, portIndex);
            h = h.ToLowerInvariant();

            string official = Defines.OFFICIAL_MASTER_SERVER.ToLowerInvariant();
            return h == official || h.EndsWith("." + official);
        }
    }
}
