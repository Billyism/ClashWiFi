using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClashWifi
{
    /// <summary>
    /// All tunable settings. Loaded from %LOCALAPPDATA%\ClashWifi\config.json (auto-created with defaults).
    /// Most users only need the tray "设置…" dialog; edit JSON only for advanced optional overrides.
    /// </summary>
    public sealed class AppConfig
    {
        // General
        public int PollIntervalSeconds = 600;

        // Wi-Fi: adapter alias + SSID (configured by the first-run wizard / Settings dialog)
        public string HotspotAdapter = "WLAN";
        public string HotspotSsid = "";
        public string UsbAdapter = "WLAN 3";
        public string UsbSsid = "";
        public bool AutoConnectHotspot = true;
        public bool AutoConnectUsb = true;

        // Clash Verge / mihomo
        public string ClashConfigDir = "";       // optional override; empty = auto-detect
        public string SanmaoProfileUid = "";     // configured by selecting a subscription in Settings
        public string ZeroProfileUid = "";       // configured by selecting a subscription in Settings
        public string NormalProfileFile = "";    // optional advanced override; empty = resolve via profiles.yaml
        public string ZeroProfileFile = "";      // optional advanced override; empty = resolve via profiles.yaml
        public string ZeroProxyMarker = "";      // optional advanced override; empty = auto-detect from Zero profile
        public string ClashController = "";      // optional advanced override; empty = read clash-verge.yaml
        public string ClashSecret = "";          // optional advanced override; empty = read clash-verge.yaml

        // Zero host / probe
        public string ZeroHost = "";
        public int ZeroPort = 7897;
        public bool ProbeTcp = true;

        // Route check (read-only; only logged, never modifies routes)
        public bool RouteCheckEnabled = true;
        public string RouteDestination = "10.0.0.0";
        public string RouteMask = "255.0.0.0";

        // Behavior
        public bool TunOnNormal = false;
        public bool TunOnZero = true;
        public bool NotifyBalloon = true;
        public bool PauseDisconnectUsb = true;  // pause action disconnects USB Wi-Fi from work SSID when possible
        public string WorkTrayColor = "";        // #RRGGBB; empty = built-in orange work tray icon

        // Update check (GitHub releases manifest)
        public bool UpdateAutoCheck = true;
        public string UpdateMirror = "https://gh-proxy.com/"; // configurable GitHub mirror prefix or {url} template; empty = direct
        public string UpdateToken = "";                       // optional GitHub token for private repo (direct requests only)

        // Timeouts (default 5 seconds)
        public int ConnectTimeoutMs = 5000;
        public int HttpTimeoutMs = 5000;

        // Logging: single file, reset when it exceeds LogMaxBytes (default 1 MB)
        public long LogMaxBytes = 1024 * 1024;

        private string _detectedConfigDir;

        public string ConfigDir
        {
            get
            {
                if (!string.IsNullOrEmpty(ClashConfigDir)) return ClashConfigDir;
                return DetectConfigDir();
            }
        }

        /// <summary>Auto-detected Clash Verge config directory (searching common locations and APPDATA dirs).</summary>
        public string DetectConfigDir()
        {
            if (_detectedConfigDir != null) return _detectedConfigDir;
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string defaultDir = Path.Combine(roaming, "io.github.clash-verge-rev.clash-verge-rev");

            List<string> candidates = new List<string>();
            AddUnique(candidates, defaultDir);
            AddUnique(candidates, Path.Combine(roaming, "io.github.clash-verge-rev.clash-verge-rev"));
            AddUnique(candidates, Path.Combine(local, "io.github.clash-verge-rev.clash-verge-rev"));
            AddUnique(candidates, Path.Combine(roaming, "clash-verge-rev"));
            AddUnique(candidates, Path.Combine(local, "clash-verge-rev"));
            try
            {
                foreach (string dir in Directory.GetDirectories(roaming))
                {
                    string name = Path.GetFileName(dir).ToLowerInvariant();
                    if (name.Contains("clash") && name.Contains("verge")) AddUnique(candidates, dir);
                }
            }
            catch { }
            try
            {
                foreach (string dir in Directory.GetDirectories(local))
                {
                    string name = Path.GetFileName(dir).ToLowerInvariant();
                    if (name.Contains("clash") && name.Contains("verge")) AddUnique(candidates, dir);
                }
            }
            catch { }

            foreach (string c in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(c, "profiles.yaml")) ||
                        File.Exists(Path.Combine(c, "clash-verge.yaml")) ||
                        Directory.Exists(Path.Combine(c, "profiles")))
                    {
                        _detectedConfigDir = c;
                        return c;
                    }
                }
                catch { }
            }
            _detectedConfigDir = defaultDir;
            return defaultDir;
        }

        private static void AddUnique(List<string> list, string item)
        {
            if (!list.Contains(item)) list.Add(item);
        }

        public string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClashWifi");
            }
        }

        public string ConfigFile { get { return Path.Combine(DataDir, "config.json"); } }
        public string LogDir { get { return Path.Combine(DataDir, "logs"); } }
        public string LogFile { get { return Path.Combine(LogDir, "ClashWifi.log"); } }
        public string RuntimeConfigFile { get { return Path.Combine(ConfigDir, "clash-verge.yaml"); } }
        public string BaseConfigFile { get { return Path.Combine(ConfigDir, "config.yaml"); } }
        public string DnsConfigFile { get { return Path.Combine(ConfigDir, "dns_config.yaml"); } }
        public string ProfilesDir { get { return Path.Combine(ConfigDir, "profiles"); } }
        public string TemplateSnapshotFile { get { return Path.Combine(DataDir, "sanmao-template.yaml"); } }

        public string NormalProfilePath
        {
            get
            {
                if (!string.IsNullOrEmpty(NormalProfileFile))
                    return Path.IsPathRooted(NormalProfileFile) ? NormalProfileFile : Path.Combine(ProfilesDir, NormalProfileFile);
                string file = ProfileStore.ResolveFile(this, SanmaoProfileUid);
                if (string.IsNullOrEmpty(file)) file = SanmaoProfileUid + ".yaml";
                return Path.IsPathRooted(file) ? file : Path.Combine(ProfilesDir, file);
            }
        }

        public string ZeroProfilePath
        {
            get
            {
                if (!string.IsNullOrEmpty(ZeroProfileFile))
                    return Path.IsPathRooted(ZeroProfileFile) ? ZeroProfileFile : Path.Combine(ProfilesDir, ZeroProfileFile);
                string file = ProfileStore.ResolveFile(this, ZeroProfileUid);
                if (string.IsNullOrEmpty(file)) file = ZeroProfileUid + ".yaml";
                return Path.IsPathRooted(file) ? file : Path.Combine(ProfilesDir, file);
            }
        }

        public const string DefaultConfigJson =
@"{
  ""pollIntervalSeconds"": 600,

  ""wifi"": {
    ""hotspotAdapter"": ""WLAN"",
    ""hotspotSsid"": """",
    ""usbAdapter"": ""WLAN 3"",
    ""usbSsid"": """",
    ""autoConnectHotspot"": true,
    ""autoConnectUsb"": true
  },

  ""clash"": {
    ""normalProfileUid"": """",
    ""zeroProfileUid"": """"
  },

  ""zero"": {
    ""host"": """",
    ""port"": 7897,
    ""probeTcp"": true
  },

  ""route"": {
    ""checkEnabled"": true,
    ""destination"": ""10.0.0.0"",
    ""mask"": ""255.0.0.0""
  },

  ""behavior"": {
    ""tunOnNormal"": false,
    ""tunOnZero"": true,
    ""notifyBalloon"": true,
    ""pauseDisconnectUsb"": true
  },

  ""appearance"": {
    ""workTrayColor"": """"
  },

  ""update"": {
    ""autoCheck"": true,
    ""mirror"": ""https://gh-proxy.com/"",
    ""token"": """"
  },

  ""timeouts"": {
    ""connectMs"": 5000,
    ""httpMs"": 5000
  },

  ""logging"": {
    ""maxBytes"": 1048576
  }
}
";

        /// <summary>Creates config.json with defaults if it does not exist. Returns null on success or an error string.</summary>
        public string EnsureConfigFile()
        {
            try
            {
                if (File.Exists(ConfigFile)) return null;
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(ConfigFile, DefaultConfigJson, new UTF8Encoding(false));
                return null;
            }
            catch (Exception ex)
            {
                return "写入默认配置文件失败: " + ex.Message;
            }
        }

        /// <summary>Reads config.json and applies it to this instance. Returns null on success or an error string.</summary>
        public string ReloadFromFile()
        {
            try
            {
                if (!File.Exists(ConfigFile)) return "配置文件不存在: " + ConfigFile;
                string text = ClashService.ReadTextShared(ConfigFile);
                _detectedConfigDir = null;
                return ApplyJson(text);
            }
            catch (Exception ex)
            {
                return "读取配置失败: " + ex.Message;
            }
        }

        /// <summary>Parses a JSON config string and applies available fields. Returns null on success or an error string.</summary>
        public string ApplyJson(string json)
        {
            try
            {
                Dictionary<string, object> root = MiniJson.Parse(json) as Dictionary<string, object>;
                if (root == null) return "配置根节点必须是 JSON 对象";

                PollIntervalSeconds = ClampInt(GetInt(root, "pollIntervalSeconds", PollIntervalSeconds), 10, 86400);

                Dictionary<string, object> wifi = Sub(root, "wifi");
                ApplyNonEmpty(ref HotspotAdapter, wifi, "hotspotAdapter");
                ApplyNonEmpty(ref HotspotSsid, wifi, "hotspotSsid");
                ApplyNonEmpty(ref UsbAdapter, wifi, "usbAdapter");
                ApplyNonEmpty(ref UsbSsid, wifi, "usbSsid");
                AutoConnectHotspot = GetBool(wifi, "autoConnectHotspot", AutoConnectHotspot);
                AutoConnectUsb = GetBool(wifi, "autoConnectUsb", AutoConnectUsb);

                Dictionary<string, object> clash = Sub(root, "clash");
                ApplyNonEmpty(ref SanmaoProfileUid, clash, "normalProfileUid");
                ApplyNonEmpty(ref ZeroProfileUid, clash, "zeroProfileUid");
                if (clash.ContainsKey("configDir")) ApplyAny(ref ClashConfigDir, clash, "configDir");
                if (clash.ContainsKey("normalProfileFile")) ApplyAny(ref NormalProfileFile, clash, "normalProfileFile");
                if (clash.ContainsKey("zeroProfileFile")) ApplyAny(ref ZeroProfileFile, clash, "zeroProfileFile");
                if (clash.ContainsKey("zeroProxyMarker")) ApplyAny(ref ZeroProxyMarker, clash, "zeroProxyMarker");
                if (clash.ContainsKey("controller")) ApplyAny(ref ClashController, clash, "controller");
                if (clash.ContainsKey("secret")) ApplyAny(ref ClashSecret, clash, "secret");

                Dictionary<string, object> zero = Sub(root, "zero");
                ApplyNonEmpty(ref ZeroHost, zero, "host");
                ZeroPort = ClampInt(GetInt(zero, "port", ZeroPort), 1, 65535);
                ProbeTcp = GetBool(zero, "probeTcp", ProbeTcp);

                Dictionary<string, object> route = Sub(root, "route");
                RouteCheckEnabled = GetBool(route, "checkEnabled", RouteCheckEnabled);
                ApplyNonEmpty(ref RouteDestination, route, "destination");
                ApplyNonEmpty(ref RouteMask, route, "mask");

                Dictionary<string, object> behavior = Sub(root, "behavior");
                TunOnNormal = GetBool(behavior, "tunOnNormal", TunOnNormal);
                TunOnZero = GetBool(behavior, "tunOnZero", TunOnZero);
                NotifyBalloon = GetBool(behavior, "notifyBalloon", NotifyBalloon);
                PauseDisconnectUsb = GetBool(behavior, "pauseDisconnectUsb", PauseDisconnectUsb);

                Dictionary<string, object> appearance = Sub(root, "appearance");
                if (appearance.ContainsKey("workTrayColor")) ApplyAny(ref WorkTrayColor, appearance, "workTrayColor");
                WorkTrayColor = (WorkTrayColor ?? "").Trim();

                Dictionary<string, object> update = Sub(root, "update");
                UpdateAutoCheck = GetBool(update, "autoCheck", UpdateAutoCheck);
                if (update.ContainsKey("mirror")) ApplyAny(ref UpdateMirror, update, "mirror");
                if (update.ContainsKey("token")) ApplyAny(ref UpdateToken, update, "token");
                UpdateMirror = (UpdateMirror ?? "").Trim();
                UpdateToken = (UpdateToken ?? "").Trim();

                Dictionary<string, object> timeouts = Sub(root, "timeouts");
                ConnectTimeoutMs = ClampInt(GetInt(timeouts, "connectMs", ConnectTimeoutMs), 1000, 120000);
                HttpTimeoutMs = ClampInt(GetInt(timeouts, "httpMs", HttpTimeoutMs), 1000, 120000);

                Dictionary<string, object> logging = Sub(root, "logging");
                LogMaxBytes = Math.Max(16 * 1024L, GetLong(logging, "maxBytes", LogMaxBytes));

                return null;
            }
            catch (Exception ex)
            {
                return "解析配置失败: " + ex.Message;
            }
        }

        private static Dictionary<string, object> Sub(Dictionary<string, object> root, string key)
        {
            object v;
            if (root != null && root.TryGetValue(key, out v))
            {
                Dictionary<string, object> d = v as Dictionary<string, object>;
                if (d != null) return d;
            }
            return new Dictionary<string, object>();
        }

        private static void ApplyNonEmpty(ref string field, Dictionary<string, object> sec, string key)
        {
            object v;
            if (!sec.TryGetValue(key, out v) || v == null) return;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(s)) field = s;
        }

        private static void ApplyAny(ref string field, Dictionary<string, object> sec, string key)
        {
            object v;
            if (!sec.TryGetValue(key, out v) || v == null) return;
            field = Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static bool GetBool(Dictionary<string, object> sec, string key, bool def)
        {
            object v;
            if (!sec.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b)) return b;
            return def;
        }

        private static int GetInt(Dictionary<string, object> sec, string key, int def)
        {
            object v;
            if (!sec.TryGetValue(key, out v) || v == null) return def;
            if (v is long) return (int)(long)v;
            if (v is double) return (int)(double)v;
            int i;
            if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return i;
            return def;
        }

        private static long GetLong(Dictionary<string, object> sec, string key, long def)
        {
            object v;
            if (!sec.TryGetValue(key, out v) || v == null) return def;
            if (v is long) return (long)v;
            if (v is double) return (long)(double)v;
            long l;
            if (long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            return def;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}