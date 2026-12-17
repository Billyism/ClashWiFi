using System;
using System.Collections.Generic;
using System.Text;

namespace ClashWifi
{
    /// <summary>Read-only diagnostics used by `ClashWifi.exe --dry-run` and by the test harness.</summary>
    public static class Diagnostics
    {
        public static string BuildDryRunReport(AppConfig cfg, Logger log)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ClashWiFi dry-run report");
            sb.AppendLine("time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("config dir: " + cfg.ConfigDir);
            sb.AppendLine("data dir: " + cfg.DataDir);
            sb.AppendLine("config file: " + cfg.ConfigFile);
            sb.AppendLine(string.Format("settings: poll={0}s, hotspot={1}->\"{2}\", usb={3}->\"{4}\", normal={5}, zero={6}, tunNormal={7}, tunZero={8}",
                cfg.PollIntervalSeconds, cfg.HotspotAdapter, cfg.HotspotSsid,
                cfg.UsbAdapter, cfg.UsbSsid,
                cfg.NormalProfilePath, cfg.ZeroProfilePath, cfg.TunOnNormal, cfg.TunOnZero));
            sb.AppendLine();

            // Wi-Fi state
            sb.AppendLine("[WLAN API connected links]");
            try
            {
                List<WifiLink> links = WlanNative.GetConnectedLinks();
                if (links.Count == 0) sb.AppendLine("  (none)");
                foreach (WifiLink l in links)
                    sb.AppendLine(string.Format("  {0} | desc={1} | ssid={2}", l.Alias, l.Description, l.Ssid));
            }
            catch (Exception ex) { sb.AppendLine("  ERROR: " + ex.Message); }

            WifiService wifi = new WifiService(cfg);
            string dHot, dUsb;
            string wlanSsid = wifi.GetSsid(cfg.HotspotAdapter, out dHot);
            string usbSsid = wifi.GetSsid(cfg.UsbAdapter, out dUsb);
            sb.AppendLine(string.Format("  {0} ssid={1}  [{2}]", cfg.HotspotAdapter, wlanSsid ?? "(not connected)", dHot));
            sb.AppendLine(string.Format("  {0} ssid={1}  [{2}]", cfg.UsbAdapter, usbSsid ?? "(not connected)", dUsb));
            bool hotspotConnected = string.Equals(wlanSsid, cfg.HotspotSsid, StringComparison.Ordinal);
            sb.AppendLine("  target would be: " + (hotspotConnected
                ? "NORMAL (三毛+喵喵, TUN off)"
                : "工位模式 (ensure USB=WORK-WIFI -> Zero payload -> TUN on)"));
            sb.AppendLine();

            // Clash controller (read-only GETs only)
            sb.AppendLine("[Clash controller]");
            ClashService clash = new ClashService(cfg, log);
            clash.LoadEndpoint();
            sb.AppendLine("  endpoint: " + clash.Controller + "  secretLength=" + (clash.Secret == null ? 0 : clash.Secret.Length));
            string pingDetail;
            bool ping = clash.Ping(out pingDetail);
            sb.AppendLine("  GET /configs: " + (ping ? "OK" : pingDetail));
            if (ping)
            {
                try { sb.AppendLine("  live is 工位模式: " + clash.IsZeroLive()); } catch (Exception ex) { sb.AppendLine("  live is 工位模式: ERROR " + ex.Message); }
                try
                {
                    Dictionary<string, object> tun = clash.GetTunObject();
                    sb.AppendLine("  live tun.enable: " + clash.GetTunEnabled());
                    sb.AppendLine("  live tun keys: " + string.Join(", ", new List<string>(tun.Keys).ToArray()));
                }
                catch (Exception ex) { sb.AppendLine("  tun read: ERROR " + ex.Message); }
            }
            sb.AppendLine();

            // USB network + routes + probe
            sb.AppendLine("[USB network / route]");
            RouteGuard guard = new RouteGuard(cfg);
            string ip, gw;
            bool hasIp = guard.TryGetIpv4(cfg.UsbAdapter, out ip, out gw);
            sb.AppendLine(string.Format("  {0}: ip={1}, gw={2}, valid={3}", cfg.UsbAdapter, ip ?? "-", gw ?? "-", hasIp));
            string routeLine = null;
            bool hasRoute = hasIp && cfg.RouteCheckEnabled && guard.HasRoute10(ip, out routeLine);
            sb.AppendLine(string.Format("  {0}/{1} via USB: {2}", cfg.RouteDestination, cfg.RouteMask,
                hasRoute ? routeLine : (cfg.RouteCheckEnabled ? "NOT FOUND" : "check disabled")));
            sb.AppendLine("  TCP " + cfg.ZeroHost + ":" + cfg.ZeroPort + ": " + (cfg.ProbeTcp ? (guard.TcpProbe(cfg.ZeroHost, cfg.ZeroPort, 2000) ? "reachable" : "unreachable") : "probe disabled"));
            sb.AppendLine();

            // Payload builders (read-only files)
            sb.AppendLine("[Payloads]");
            PayloadBuilder pb = new PayloadBuilder(cfg, log);
            PayloadCheck sanmao = pb.CheckSanmao();
            sb.AppendLine(string.Format("  三毛 merge: valid={0}, len={1}, template={2}, detail={3}", sanmao.Valid, sanmao.Length, sanmao.Source ?? "-", sanmao.Detail));
            PayloadCheck zero = pb.CheckZero();
            sb.AppendLine(string.Format("  工位配置 raw:  valid={0}, len={1}, source={2}, detail={3}", zero.Valid, zero.Length, zero.Source ?? "-", zero.Detail));
            sb.AppendLine();
            sb.AppendLine("NOTE: dry-run performs no PUT/PATCH, no Wi-Fi connect, no process kills.");

            string report = sb.ToString();
            log.Info("dry-run report generated (" + report.Length + " chars)");
            return report;
        }
    }
}