using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace ClashWifi
{
    public sealed class ClashProfile
    {
        public string Uid;
        public string Name;
        public string File;
        public string Type;

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Name) && Name != "null") return Name;
                return Uid;
            }
        }

        public override string ToString()
        {
            return DisplayName + "  [" + Uid + "]";
        }
    }

    /// <summary>
    /// Reads Clash Verge's profiles.yaml so the settings dialog can list subscriptions by their Verge names
    /// instead of asking the user to type profile UIDs.
    /// </summary>
    public static class ProfileStore
    {
        public static List<ClashProfile> LoadProfiles(AppConfig cfg)
        {
            List<ClashProfile> result = new List<ClashProfile>();
            string path = Path.Combine(cfg.ConfigDir, "profiles.yaml");
            if (!File.Exists(path)) return result;
            string text;
            try { text = ClashService.ReadTextShared(path); }
            catch { return result; }

            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            ClashProfile current = null;
            bool inItems = false;
            foreach (string raw in lines)
            {
                if (!inItems)
                {
                    if (raw.StartsWith("items:")) inItems = true;
                    continue;
                }
                if (raw.StartsWith("- "))
                {
                    Flush(result, current);
                    current = new ClashProfile();
                    ParseField(current, raw.Substring(2));
                }
                else if (raw.Length > 0 && !char.IsWhiteSpace(raw[0]))
                {
                    // next top-level key: items block ended
                    Flush(result, current);
                    current = null;
                    inItems = false;
                }
                else if (current != null && raw.StartsWith("  ") && !raw.StartsWith("   "))
                {
                    ParseField(current, raw.Trim());
                }
            }
            Flush(result, current);
            return result;
        }

        private static void Flush(List<ClashProfile> result, ClashProfile p)
        {
            if (p == null || string.IsNullOrEmpty(p.Uid)) return;
            if (p.Type == "remote" || p.Type == "local")
            {
                result.Add(p);
            }
        }

        private static void ParseField(ClashProfile p, string text)
        {
            int idx = text.IndexOf(':');
            if (idx <= 0) return;
            string key = text.Substring(0, idx).Trim();
            string value = text.Substring(idx + 1).Trim();
            if (value.Length >= 2 && ((value[0] == '"' && value[value.Length - 1] == '"') || (value[0] == '\'' && value[value.Length - 1] == '\'')))
                value = value.Substring(1, value.Length - 2);
            if (key == "uid") p.Uid = value;
            else if (key == "name") p.Name = value;
            else if (key == "file") p.File = value;
            else if (key == "type") p.Type = value;
        }

        public static string ResolveFile(AppConfig cfg, string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            List<ClashProfile> list = LoadProfiles(cfg);
            foreach (ClashProfile p in list)
            {
                if (p.Uid == uid && !string.IsNullOrEmpty(p.File)) return p.File;
            }
            return null;
        }

        /// <summary>Reads the first proxy name from a profile's proxies section (used to auto-detect Zero marker).</summary>
        public static string DetectFirstProxyName(string profilePath)
        {
            try
            {
                if (string.IsNullOrEmpty(profilePath) || !File.Exists(profilePath)) return null;
                string text = ClashService.ReadTextShared(profilePath);
                string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                bool inProxies = false;
                foreach (string line in lines)
                {
                    if (!inProxies)
                    {
                        if (Regex.IsMatch(line, @"^proxies:\s*$")) inProxies = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^[A-Za-z0-9_\-]+:")) break; // next top-level section
                    Match m = Regex.Match(line, @"^\s*-\s*name:\s*(.+?)\s*$");
                    if (m.Success)
                    {
                        string name = m.Groups[1].Value.Trim();
                        if (name.Length >= 2 && ((name[0] == '"' && name[name.Length - 1] == '"') || (name[0] == '\'' && name[name.Length - 1] == '\'')))
                            name = name.Substring(1, name.Length - 2);
                        if (!string.IsNullOrEmpty(name)) return name;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}