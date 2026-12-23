using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using ClashWifi;

namespace ClashWifiTests
{
    internal static class RunTests
    {
        private static int _failed;
        private static int _passed;

        private static void Check(bool condition, string name, string detail)
        {
            if (condition) { _passed++; Console.WriteLine("PASS  " + name); }
            else { _failed++; Console.WriteLine("FAIL  " + name + (detail == null ? "" : " :: " + detail)); }
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            AppConfig cfg = new AppConfig();
            string localCfgErr = cfg.ReloadFromFile();
            Console.WriteLine("== ClashWiFi logic tests (read-only, no mode switching) ==");
            if (localCfgErr != null) Console.WriteLine("NOTE: local config not loaded (" + localCfgErr + ")");

            TestMiniJson();
            TestPollInterval();
            TestConfig(cfg);
            TestUpdateChecker();
            TestTrayColor();
            TestTunPatchShape();
            TestSections();

            Logger log = new Logger(cfg);
            PayloadBuilder pb = new PayloadBuilder(cfg, log);
            TestPayloads(pb, cfg);

            Console.WriteLine();
            Console.WriteLine("== Dry-run diagnostics (read-only) ==");
            try
            {
                string report = Diagnostics.BuildDryRunReport(cfg, log);
                Console.WriteLine(report);
                string reportFile = Path.Combine(Path.GetTempPath(), "clashwifi-test", "dryrun-report.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(reportFile));
                File.WriteAllText(reportFile, report, new UTF8Encoding(false));
                Console.WriteLine("Report saved: " + reportFile);
            }
            catch (Exception ex)
            {
                Check(false, "dry-run diagnostics", ex.ToString());
            }

            Console.WriteLine();
            Console.WriteLine(string.Format("SUMMARY: passed={0}, failed={1}", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void TestMiniJson()
        {
            string sample = "{\"a\":1,\"b\":true,\"c\":\"中文\\\"x\\\"\",\"d\":[1,2.5,null,false],\"e\":{\"nested\":\"ok\"}}";
            object parsed = MiniJson.Parse(sample);
            Dictionary<string, object> d = parsed as Dictionary<string, object>;
            Check(d != null, "json parse object", null);
            if (d == null) return;
            Check(Convert.ToInt64(d["a"]) == 1, "json number int", null);
            Check(d["b"] is bool && (bool)d["b"], "json bool", null);
            Check((string)d["c"] == "中文\"x\"", "json escaped string", (string)d["c"]);
            List<object> arr = d["d"] as List<object>;
            Check(arr != null && arr.Count == 4 && arr[2] == null, "json array", null);
            string reserialized = MiniJson.Serialize(parsed);
            Dictionary<string, object> d2 = MiniJson.Parse(reserialized) as Dictionary<string, object>;
            Check(d2 != null && (string)d2["c"] == "中文\"x\"", "json roundtrip", reserialized);

            string pretty = MiniJson.SerializePretty(parsed);
            Dictionary<string, object> d3 = MiniJson.Parse(pretty) as Dictionary<string, object>;
            Check(d3 != null && (string)d3["c"] == "中文\"x\"" && Convert.ToInt64(d3["a"]) == 1, "json pretty roundtrip", null);
            Check(pretty.IndexOf("\n  \"a\":", StringComparison.Ordinal) >= 0, "json pretty indentation", null);
        }

        private static void TestPollInterval()
        {
            int sec;
            Check(SettingsForm.TryParsePollInterval("30秒", out sec) && sec == 30, "poll interval 30秒", null);
            Check(SettingsForm.TryParsePollInterval("1分钟", out sec) && sec == 60, "poll interval 1分钟", null);
            Check(SettingsForm.TryParsePollInterval("3分钟", out sec) && sec == 180, "poll interval 3分钟", null);
            Check(SettingsForm.TryParsePollInterval("5分钟", out sec) && sec == 300, "poll interval 5分钟", null);
            Check(SettingsForm.TryParsePollInterval("10分钟", out sec) && sec == 600, "poll interval 10分钟", null);
            Check(SettingsForm.TryParsePollInterval("90", out sec) && sec == 90, "poll interval raw seconds", null);
            Check(SettingsForm.TryParsePollInterval("1.5分钟", out sec) && sec == 90, "poll interval decimal minutes", null);
            Check(SettingsForm.TryParsePollInterval("2m", out sec) && sec == 120, "poll interval m suffix", null);
            Check(SettingsForm.TryParsePollInterval("45s", out sec) && sec == 45, "poll interval s suffix", null);
            Check(!SettingsForm.TryParsePollInterval("abc", out sec), "poll interval rejects text", null);
            Check(!SettingsForm.TryParsePollInterval("5", out sec), "poll interval rejects below 10s", null);
            Check(!SettingsForm.TryParsePollInterval("999999", out sec), "poll interval rejects above max", null);
        }

        private static void TestConfig(AppConfig cfg)
        {
            AppConfig def = new AppConfig();
            string err = def.ApplyJson(AppConfig.DefaultConfigJson);
            Check(err == null, "default config json parses", err);
            Check(def.PollIntervalSeconds == 600 && string.IsNullOrEmpty(def.HotspotSsid) && string.IsNullOrEmpty(def.UsbSsid), "generic defaults have no machine-specific Wi-Fi", null);
            Check(string.IsNullOrEmpty(def.SanmaoProfileUid) && string.IsNullOrEmpty(def.ZeroProfileUid) && string.IsNullOrEmpty(def.ZeroHost), "generic defaults have no profile uids/host", null);
            Check(def.ConnectTimeoutMs == 5000 && def.HttpTimeoutMs == 5000, "default timeouts are 5s", null);
            Check(def.LogMaxBytes == 1048576, "default log max is 1MB", null);
            Check(def.PauseDisconnectUsb, "default pauseDisconnectUsb is true", null);
            Check(def.UpdateAutoCheck && def.UpdateMirror == "https://gh-proxy.com/" && def.UpdateToken == "", "default update settings", null);
            string detected = def.ConfigDir;
            Check(!string.IsNullOrEmpty(detected), "Clash Verge config dir auto-detected", detected);
            List<ClashProfile> profiles = ProfileStore.LoadProfiles(def);
            if (profiles.Count > 0)
            {
                bool foundNormal = false, foundZero = false;
                foreach (ClashProfile p in profiles)
                {
                    if (p.Uid == cfg.SanmaoProfileUid) foundNormal = true;
                    if (p.Uid == cfg.ZeroProfileUid) foundZero = true;
                }
                Check(foundNormal && foundZero, "normal and zero profiles present in profiles.yaml", null);
                string zeroMarker = ProfileStore.DetectFirstProxyName(cfg.ZeroProfilePath);
                Check(!string.IsNullOrEmpty(zeroMarker), "Zero proxy marker auto-detected", zeroMarker);
            }

            string custom = "{\"pollIntervalSeconds\":120,\"wifi\":{\"hotspotAdapter\":\"Wi-Fi\",\"hotspotSsid\":\"PhoneSSID\",\"usbAdapter\":\"WLAN 9\",\"usbSsid\":\"CampusSSID\",\"autoConnectHotspot\":false,\"autoConnectUsb\":false},\"clash\":{\"configDir\":\"D:\\\\verge\",\"normalProfileUid\":\"N1\",\"normalProfileFile\":\"\",\"zeroProfileUid\":\"Z1\",\"zeroProfileFile\":\"custom-zero.yaml\",\"zeroProxyMarker\":\"ZeroX\",\"controller\":\"http://127.0.0.1:9999\",\"secret\":\"abc\"},\"zero\":{\"host\":\"10.9.9.9\",\"port\":7999,\"probeTcp\":false},\"route\":{\"checkEnabled\":false,\"destination\":\"172.16.0.0\",\"mask\":\"255.240.0.0\"},\"behavior\":{\"tunOnNormal\":true,\"tunOnZero\":false,\"notifyBalloon\":false,\"pauseDisconnectUsb\":false},\"timeouts\":{\"connectMs\":5000,\"httpMs\":3000},\"logging\":{\"maxBytes\":102400},\"update\":{\"autoCheck\":false,\"mirror\":\"https://mirror.example/{url}\",\"token\":\"tok\"}}";
            AppConfig c = new AppConfig();
            err = c.ApplyJson(custom);
            Check(err == null, "custom config json parses", err);
            Check(c.PollIntervalSeconds == 120, "config pollInterval", null);
            Check(c.HotspotAdapter == "Wi-Fi" && c.HotspotSsid == "PhoneSSID" && !c.AutoConnectHotspot, "config wifi hotspot", null);
            Check(c.UsbAdapter == "WLAN 9" && c.UsbSsid == "CampusSSID" && !c.AutoConnectUsb, "config wifi usb", null);
            Check(c.ConfigDir == "D:\\verge", "config clash dir", c.ConfigDir);
            Check(c.NormalProfilePath.EndsWith("N1.yaml", StringComparison.Ordinal), "config normal profile path", c.NormalProfilePath);
            Check(c.ZeroProfilePath.EndsWith("custom-zero.yaml", StringComparison.Ordinal), "config zero profile file", c.ZeroProfilePath);
            Check(c.ZeroProxyMarker == "ZeroX" && c.ClashController == "http://127.0.0.1:9999" && c.ClashSecret == "abc", "config clash endpoint overrides", null);
            Check(c.ZeroHost == "10.9.9.9" && c.ZeroPort == 7999 && !c.ProbeTcp, "config zero", null);
            Check(!c.RouteCheckEnabled && c.RouteDestination == "172.16.0.0" && c.RouteMask == "255.240.0.0", "config route", null);
            Check(c.TunOnNormal && !c.TunOnZero && !c.NotifyBalloon, "config behavior", null);
            Check(!c.PauseDisconnectUsb, "config behavior pauseDisconnectUsb", null);
            Check(c.ConnectTimeoutMs == 5000 && c.HttpTimeoutMs == 3000, "config timeouts", null);
            Check(c.LogMaxBytes == 102400, "config logging", null);
            Check(!c.UpdateAutoCheck && c.UpdateMirror == "https://mirror.example/{url}" && c.UpdateToken == "tok", "config update", null);

            err = c.ApplyJson("{ not valid json");
            Check(err != null, "invalid config json reports error", null);
            err = c.ApplyJson("[]");
            Check(err != null, "non-object config json reports error", null);
        }

        private static void TestUpdateChecker()
        {
            string raw = "https://raw.githubusercontent.com/Billyism/ClashWiFi/main/latest.json";
            Check(UpdateChecker.BuildMirrorUrl("", raw) == raw, "update mirror empty = direct", null);
            Check(UpdateChecker.BuildMirrorUrl("https://gh-proxy.com/", raw) == "https://gh-proxy.com/" + raw, "update mirror prefix", null);
            Check(UpdateChecker.BuildMirrorUrl("https://gh-proxy.com", raw) == "https://gh-proxy.com/" + raw, "update mirror adds slash", null);
            Check(UpdateChecker.BuildMirrorUrl("https://m.example/?u={url}", raw) == "https://m.example/?u=" + raw, "update mirror url template", null);
            Check(UpdateChecker.NormalizeVersion("v1.2.3") == "1.2.3" && UpdateChecker.NormalizeVersion("1.2.3-beta") == "1.2.3", "update normalize version", null);
            Check(UpdateChecker.CompareVersions("1.0.13", "1.0.12") > 0, "update compare newer", null);
            Check(UpdateChecker.CompareVersions("1.0.12", "1.0.12") == 0, "update compare equal", null);
            Check(UpdateChecker.CompareVersions("1.0.9", "1.0.10") < 0, "update compare numeric parts", null);
            Check(UpdateChecker.CompareVersions("v1.1", "1.0.99") > 0, "update compare length", null);
            string err;
            UpdateCheckResult parsed = UpdateChecker.ParseManifest("{\"version\":\"v99.0.0\",\"notes\":\"test\",\"downloadUrl\":\"https://example.com/setup.exe\"}", "test", out err);
            Check(parsed != null && parsed.Success && parsed.UpdateAvailable && parsed.LatestVersion == "99.0.0" && parsed.DownloadUrl == "https://example.com/setup.exe", "update manifest parses newer", err);
            parsed = UpdateChecker.ParseManifest("{\"version\":\"1.0.0\"}", "test", out err);
            Check(parsed != null && parsed.Success && !parsed.UpdateAvailable, "update manifest parses older", err);
            parsed = UpdateChecker.ParseManifest("not json", "test", out err);
            Check(parsed == null && !string.IsNullOrEmpty(err), "update manifest rejects bad json", null);
        }

        private static void TestTrayColor()
        {
            Color c;
            string hex;
            Check(TrayIconRenderer.TryParseHexColor("#3b82f6", out c, out hex) && c.R == 0x3B && c.G == 0x82 && c.B == 0xF6 && hex == "#3B82F6", "tray color parse #RRGGBB", hex);
            Check(TrayIconRenderer.TryParseHexColor("ff8800", out c, out hex) && c.R == 0xFF && c.G == 0x88 && c.B == 0 && hex == "#FF8800", "tray color parse without #", hex);
            Check(!TrayIconRenderer.TryParseHexColor("red", out c, out hex), "tray color rejects name", null);
            Check(!TrayIconRenderer.TryParseHexColor("#12345", out c, out hex), "tray color rejects short hex", null);
            Check(!TrayIconRenderer.TryParseHexColor("#GGGGGG", out c, out hex), "tray color rejects non-hex", null);
            Check(!TrayIconRenderer.TryParseHexColor("", out c, out hex), "tray color rejects empty", null);

            TrayIconPalette blue = TrayIconRenderer.BuildWorkPalette(Color.FromArgb(0x3B, 0x82, 0xF6));
            Check(!blue.WasAdjusted && blue.Top.ToArgb() == Color.FromArgb(0x3B, 0x82, 0xF6).ToArgb(), "tray palette blue keeps selected top", null);
            Check(blue.Bottom.GetBrightness() < blue.Top.GetBrightness() && blue.Edge.GetBrightness() <= blue.Bottom.GetBrightness(), "tray palette derives darker bottom/edge", null);
            TrayIconPalette light = TrayIconRenderer.BuildWorkPalette(Color.FromArgb(0xFF, 0xF2, 0x00));
            Check(light.WasAdjusted && light.Top.GetBrightness() < 1f, "tray palette auto-darkens very light color", null);

            using (Bitmap preview = TrayIconRenderer.RenderWorkBitmap(32, blue))
            {
                Check(preview.Width == 32 && preview.Height == 32, "tray preview bitmap size", null);
                Check(preview.GetPixel(16, 16).A > 0, "tray preview bitmap has content", null);
                Check(preview.GetPixel(0, 0).A == 0, "tray preview bitmap transparent corner", null);
            }
            using (Icon icon = TrayIconRenderer.CreateWorkIcon(blue))
            {
                Check(icon != null && icon.Width > 0 && icon.Height > 0, "tray custom icon creates", null);
            }
        }

        private static void TestTunPatchShape()
        {
            string configs = "{\"mixed-port\":7890,\"tun\":{\"enable\":false,\"stack\":\"System\",\"mtu\":1500,\"dns-hijack\":[\"any:53\"],\"auto-route\":true},\"mode\":\"rule\"}";
            Dictionary<string, object> root = MiniJson.Parse(configs) as Dictionary<string, object>;
            Dictionary<string, object> tun = root["tun"] as Dictionary<string, object>;
            tun["enable"] = true;
            Dictionary<string, object> wrapper = new Dictionary<string, object>();
            wrapper["tun"] = tun;
            string body = MiniJson.Serialize(wrapper);
            Dictionary<string, object> reparsed = MiniJson.Parse(body) as Dictionary<string, object>;
            Dictionary<string, object> tun2 = reparsed["tun"] as Dictionary<string, object>;
            Check(tun2["enable"] is bool && (bool)tun2["enable"], "tun patch enable=true", body);
            Check((string)tun2["stack"] == "System", "tun patch preserves stack", body);
            Check(Convert.ToInt64(tun2["mtu"]) == 1500, "tun patch preserves mtu", body);
            List<object> hijack = tun2["dns-hijack"] as List<object>;
            Check(hijack != null && hijack.Count == 1 && (string)hijack[0] == "any:53", "tun patch preserves dns-hijack", body);
            Check(body.StartsWith("{\"tun\":{"), "tun patch body is {\"tun\":{...}}", body);
        }

        private static void TestSections()
        {
            string yaml = "# comment\r\nproxies:\r\n  - name: a\r\n    server: 1.2.3.4\r\nrules:\r\n  - MATCH,DIRECT\r\n";
            List<KeyValuePair<string, string>> secs = PayloadBuilder.ParseSections(yaml);
            Check(secs.Count == 2, "section count", secs.Count.ToString());
            if (secs.Count == 2)
            {
                Check(secs[0].Key == "proxies" && secs[0].Value.IndexOf("server: 1.2.3.4") >= 0, "section proxies", null);
                Check(secs[1].Key == "rules" && secs[1].Value.IndexOf("MATCH,DIRECT") >= 0, "section rules", null);
            }
        }

        private static void TestPayloads(PayloadBuilder pb, AppConfig cfg)
        {
            string outDir = Path.Combine(Path.GetTempPath(), "clashwifi-test");
            Directory.CreateDirectory(outDir);

            PayloadCheck sm = pb.CheckSanmao();
            Check(sm.Valid, "三毛 payload builds", sm.Detail);
            Console.WriteLine(string.Format("      三毛: len={0}, template={1}", sm.Length, sm.Source ?? "-"));
            if (sm.Valid)
            {
                try
                {
                    string smYaml = pb.BuildSanmaoPayload();
                    string smPath = Path.Combine(outDir, "sanmao-merged.yaml");
                    File.WriteAllText(smPath, smYaml, new UTF8Encoding(false));
                    Console.WriteLine("      dumped: " + smPath);
                    Check(smYaml.IndexOf("external-controller:", StringComparison.Ordinal) >= 0, "三毛 has external-controller", null);
                    Check(smYaml.IndexOf("proxy-groups:", StringComparison.Ordinal) >= 0, "三毛 has proxy-groups", null);
                    string zeroHost = (cfg.ZeroHost ?? "").Trim();
                    if (zeroHost.Length > 0)
                        Check(smYaml.IndexOf(zeroHost, StringComparison.Ordinal) < 0, "三毛 has no Zero host", null);
                }
                catch (Exception ex) { Check(false, "三毛 payload dump", ex.Message); }
            }

            PayloadCheck z = pb.CheckZero();
            Check(z.Valid, "Zero payload builds", z.Detail);
            Console.WriteLine(string.Format("      Zero: len={0}", z.Length));
            if (z.Valid)
            {
                try
                {
                    string zYaml = pb.BuildZeroPayload();
                    string zPath = Path.Combine(outDir, "zero-payload.yaml");
                    File.WriteAllText(zPath, zYaml, new UTF8Encoding(false));
                    Console.WriteLine("      dumped: " + zPath);
                    string zeroHost = (cfg.ZeroHost ?? "").Trim();
                    if (zeroHost.Length > 0)
                        Check(zYaml.IndexOf(zeroHost, StringComparison.Ordinal) >= 0, "Zero has Zero host", null);
                }
                catch (Exception ex) { Check(false, "Zero payload dump", ex.Message); }
            }
        }
    }
}