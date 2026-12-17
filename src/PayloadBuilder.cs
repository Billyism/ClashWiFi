using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ClashWifi
{
    public sealed class PayloadCheck
    {
        public string Source;
        public int Length;
        public bool Valid;
        public string Detail;
    }

    /// <summary>
    /// Builds the raw YAML payloads for PUT /configs:
    ///  - Zero: raw profiles\LcKm7x8XPlna.yaml, re-read on every switch.
    ///  - 三毛: fresh profiles\RbuMnFfg0ExS.yaml body merged with Clash Verge's runtime general settings
    ///          (external-controller / secret / ports / tun / dns / ...) captured from clash-verge.yaml.
    /// The profile file is the single source of truth and is never cached, so auto-updates are picked up.
    /// </summary>
    public sealed class PayloadBuilder
    {
        private static readonly Regex TopKeyRegex = new Regex(@"^([A-Za-z0-9_\-]+):", RegexOptions.Compiled);
        private static readonly string[] BodyKeys = new string[] { "proxies", "proxy-groups", "rules", "rule-providers" };
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly AppConfig _cfg;
        private readonly Logger _log;

        public PayloadBuilder(AppConfig cfg, Logger log) { _cfg = cfg; _log = log; }

        public string ZeroProfilePath { get { return _cfg.ZeroProfilePath; } }
        public string SanmaoProfilePath { get { return _cfg.NormalProfilePath; } }

        public string BuildZeroPayload()
        {
            string text = ClashService.ReadTextShared(ZeroProfilePath);
            if (text.IndexOf("proxies:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Zero profile has no proxies section: " + ZeroProfilePath);
            if (text.IndexOf(_cfg.ZeroHost, StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Zero profile does not point to " + _cfg.ZeroHost + ": " + ZeroProfilePath);
            return text;
        }

        public string BuildSanmaoPayload()
        {
            string ignored;
            return BuildSanmaoPayload(out ignored);
        }

        public string BuildSanmaoPayload(out string templateSource)
        {
            string profileText = ClashService.ReadTextShared(SanmaoProfilePath);
            List<KeyValuePair<string, string>> profileSecs = ParseSections(profileText);
            Dictionary<string, string> profileMap = ToMap(profileSecs);
            if (!profileMap.ContainsKey("proxies") || !profileMap.ContainsKey("rules") || !profileMap.ContainsKey("proxy-groups"))
                throw new InvalidOperationException("三毛 profile is missing proxies/proxy-groups/rules: " + SanmaoProfilePath);

            string templateText = LoadTemplate(out templateSource);
            List<KeyValuePair<string, string>> templateSecs = ParseSections(templateText);

            HashSet<string> body = new HashSet<string>(BodyKeys, StringComparer.Ordinal);
            HashSet<string> emitted = new HashSet<string>(StringComparer.Ordinal);
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> sec in templateSecs)
            {
                if (body.Contains(sec.Key))
                {
                    string fresh;
                    if (profileMap.TryGetValue(sec.Key, out fresh))
                    {
                        AppendSection(sb, fresh);
                        emitted.Add(sec.Key);
                    }
                    continue;
                }
                AppendSection(sb, sec.Value);
            }
            foreach (KeyValuePair<string, string> sec in profileSecs)
            {
                if (body.Contains(sec.Key) && !emitted.Contains(sec.Key))
                {
                    AppendSection(sb, sec.Value);
                    emitted.Add(sec.Key);
                }
            }

            string result = sb.ToString();
            ValidateSanmao(result, templateSource);
            return result;
        }

        private void ValidateSanmao(string yaml, string templateSource)
        {
            if (yaml.IndexOf("external-controller:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Merged 三毛 payload lacks external-controller (template=" + templateSource + ").");
            if (yaml.IndexOf("secret:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Merged 三毛 payload lacks secret (template=" + templateSource + ").");
            if (yaml.IndexOf("proxies:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Merged 三毛 payload lacks proxies.");
            if (yaml.IndexOf("proxy-groups:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Merged 三毛 payload lacks proxy-groups.");
            if (yaml.IndexOf("rules:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Merged 三毛 payload lacks rules.");
            if (yaml.IndexOf(_cfg.ZeroHost, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Merged 三毛 payload unexpectedly contains Zero host.");
        }

        private string LoadTemplate(out string source)
        {
            // Primary source: Clash Verge's own base config.yaml + dns_config.yaml.
            // These are independent of which subscription is currently active, so they stay valid
            // even after the user switches Verge's GUI to Zero (clash-verge.yaml then contains Zero).
            try
            {
                string composed;
                if (TryComposeFromVergeBase(out composed))
                {
                    try
                    {
                        Directory.CreateDirectory(_cfg.DataDir);
                        File.WriteAllText(_cfg.TemplateSnapshotFile, composed, Utf8NoBom);
                    }
                    catch (Exception ex) { _log.Warn("Save template snapshot failed: " + ex.Message); }
                    source = "config.yaml+dns_config.yaml";
                    return composed;
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Compose template from config.yaml failed: " + ex.Message);
            }

            // Fallback 1: last known good composed template.
            if (File.Exists(_cfg.TemplateSnapshotFile))
            {
                string snapshot = ClashService.ReadTextShared(_cfg.TemplateSnapshotFile);
                if (IsValidGeneralTemplate(snapshot)) { source = "snapshot"; return snapshot; }
            }

            // Fallback 2: current runtime config, only when it is NOT a Zero-profile runtime.
            try
            {
                if (File.Exists(_cfg.RuntimeConfigFile))
                {
                    string runtime = ClashService.ReadTextShared(_cfg.RuntimeConfigFile);
                    if (IsValidSanmaoTemplate(runtime)) { source = "clash-verge.yaml"; return runtime; }
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Read clash-verge.yaml failed: " + ex.Message);
            }

            throw new InvalidOperationException("No valid 三毛 runtime template (config.yaml missing/invalid and no usable fallback).");
        }

        /// <summary>
        /// Builds the general runtime part of a 三毛 payload from Verge's base config.yaml,
        /// adds profile.store-selected and the DNS override from dns_config.yaml.
        /// </summary>
        private bool TryComposeFromVergeBase(out string composed)
        {
            composed = null;
            if (!File.Exists(_cfg.BaseConfigFile)) return false;
            string baseText = ClashService.ReadTextShared(_cfg.BaseConfigFile);
            if (string.IsNullOrEmpty(baseText)) return false;
            if (baseText.IndexOf("external-controller:", StringComparison.Ordinal) < 0) return false;
            if (baseText.IndexOf("secret:", StringComparison.Ordinal) < 0) return false;

            List<KeyValuePair<string, string>> secs = ParseSections(baseText);
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            StringBuilder sb = new StringBuilder();
            bool hasProfile = false;
            foreach (KeyValuePair<string, string> sec in secs)
            {
                keys.Add(sec.Key);
                string text = sec.Value;
                if (sec.Key == "tun" && !Regex.IsMatch(text, @"(?m)^\s+enable\s*:"))
                {
                    text = text.TrimEnd('\n') + "\n  enable: false";
                }
                AppendSection(sb, text);
                if (sec.Key == "profile") hasProfile = true;
            }
            if (!hasProfile)
            {
                AppendSection(sb, "profile:\n  store-selected: true");
            }

            if (File.Exists(_cfg.DnsConfigFile))
            {
                string dnsText = ClashService.ReadTextShared(_cfg.DnsConfigFile);
                if (!string.IsNullOrEmpty(dnsText.Trim()))
                {
                    StringBuilder dns = new StringBuilder();
                    dns.Append("dns:\n");
                    string[] dnsLines = dnsText.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                    foreach (string line in dnsLines)
                    {
                        if (line.Trim().Length == 0) continue;
                        if (line.TrimStart().StartsWith("#")) continue;
                        dns.Append("  ").Append(line).Append('\n');
                    }
                    AppendSection(sb, dns.ToString());
                }
            }

            string result = sb.ToString();
            if (result.IndexOf("proxies:", StringComparison.Ordinal) < 0 &&
                result.IndexOf("external-controller:", StringComparison.Ordinal) >= 0)
            {
                composed = result;
                return true;
            }
            return false;
        }

        private bool IsValidGeneralTemplate(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("external-controller:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("secret:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("tun:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf(_cfg.ZeroHost, StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        private bool IsValidSanmaoTemplate(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("external-controller:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("secret:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("proxies:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("proxy-groups:", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("rules:", StringComparison.Ordinal) < 0) return false;
            if (Regex.IsMatch(text, @"(?m)^\s*(-\s*)?server:\s*" + Regex.Escape(_cfg.ZeroHost))) return false;
            if (text.IndexOf(_cfg.ZeroHost, StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        /// <summary>Non-throwing check used by the dry-run diagnostics.</summary>
        public PayloadCheck CheckSanmao()
        {
            PayloadCheck c = new PayloadCheck();
            try
            {
                string src;
                string yaml = BuildSanmaoPayload(out src);
                c.Source = src;
                c.Length = yaml.Length;
                c.Valid = true;
                c.Detail = "ok";
            }
            catch (Exception ex) { c.Valid = false; c.Detail = ex.Message; }
            return c;
        }

        public PayloadCheck CheckZero()
        {
            PayloadCheck c = new PayloadCheck();
            try
            {
                string yaml = BuildZeroPayload();
                c.Source = ZeroProfilePath;
                c.Length = yaml.Length;
                c.Valid = true;
                c.Detail = "ok";
            }
            catch (Exception ex) { c.Valid = false; c.Detail = ex.Message; }
            return c;
        }

        private static void AppendSection(StringBuilder sb, string sectionText)
        {
            if (string.IsNullOrEmpty(sectionText)) return;
            sb.Append(sectionText.TrimEnd('\n'));
            sb.Append('\n');
        }

        /// <summary>
        /// Splits a top-level mihomo YAML into ordered (key, sectionText) pairs. Preamble comments are dropped.
        /// </summary>
        public static List<KeyValuePair<string, string>> ParseSections(string text)
        {
            if (text == null) text = "";
            string norm = text.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = norm.Split('\n');
            List<KeyValuePair<string, string>> sections = new List<KeyValuePair<string, string>>();
            string curKey = null;
            StringBuilder cur = new StringBuilder();
            foreach (string line in lines)
            {
                Match m = TopKeyRegex.Match(line);
                if (m.Success)
                {
                    if (curKey != null) sections.Add(new KeyValuePair<string, string>(curKey, cur.ToString().TrimEnd('\n')));
                    curKey = m.Groups[1].Value;
                    cur = new StringBuilder();
                    cur.Append(line).Append('\n');
                }
                else if (curKey != null)
                {
                    cur.Append(line).Append('\n');
                }
            }
            if (curKey != null) sections.Add(new KeyValuePair<string, string>(curKey, cur.ToString().TrimEnd('\n')));
            return sections;
        }

        private static Dictionary<string, string> ToMap(List<KeyValuePair<string, string>> sections)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> s in sections) map[s.Key] = s.Value;
            return map;
        }
    }
}