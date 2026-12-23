using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClashWifi
{
    /// <summary>Wi-Fi status reading and connecting using saved Windows WLAN profiles (no password in code).</summary>
    public sealed class WifiService
    {
        private readonly AppConfig _cfg;

        public WifiService(AppConfig cfg) { _cfg = cfg; }

        /// <summary>Dictionary alias -> connected SSID. Interfaces not connected are absent.</summary>
        public Dictionary<string, string> GetConnectedSsids()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<WifiLink> links;
            try { links = WlanNative.GetConnectedLinks(); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("WLAN API query failed: " + ex.Message, ex);
            }
            foreach (WifiLink link in links)
            {
                if (!string.IsNullOrEmpty(link.Alias)) map[link.Alias] = link.Ssid ?? "";
            }
            return map;
        }

        public string GetSsid(string alias, out string diagnostics)
        {
            diagnostics = "";
            try
            {
                List<WifiLink> links = WlanNative.GetConnectedLinks();
                List<string> parts = new List<string>();
                string found = null;
                foreach (WifiLink l in links)
                {
                    parts.Add(string.Format("{0}({1})={2}", l.Alias, l.Description, l.Ssid));
                    if (string.Equals(l.Alias, alias, StringComparison.OrdinalIgnoreCase)) found = l.Ssid;
                }
                diagnostics = parts.Count == 0 ? "(no connected wlan interface)" : string.Join("; ", parts.ToArray());
                return found;
            }
            catch (Exception ex)
            {
                diagnostics = "WLAN API error: " + ex.Message;
                return null;
            }
        }

        /// <summary>Returns wireless adapter list (connected first).</summary>
        public List<WlanAdapterInfo> GetWlanAdapters()
        {
            List<WlanAdapterInfo> list = WlanNative.GetAllWlanAdapters();
            list.Sort(delegate(WlanAdapterInfo a, WlanAdapterInfo b)
            {
                if (a.State == 1 && b.State != 1) return -1;
                if (a.State != 1 && b.State == 1) return 1;
                return string.Compare(a.Alias, b.Alias, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>Scans nearby Wi-Fi SSIDs (netsh wlan show networks) plus currently connected SSIDs.</summary>
        public List<string> ScanNearbySsids()
        {
            List<string> result = new List<string>();
            try
            {
                foreach (WifiLink l in WlanNative.GetConnectedLinks()) AddUnique(result, l.Ssid);
            }
            catch { }
            try
            {
                // Prefer the native WLAN API: returns all visible SSIDs on every wireless adapter,
                // independent of console codepage and netsh parsing.
                foreach (string ssid in WlanNative.GetAvailableSsids()) AddUnique(result, ssid);
            }
            catch { }
            if (result.Count <= 1)
            {
                // Fallback: netsh (UTF-8 output on Windows 10/11; regex must not cross newlines).
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = Path.Combine(Environment.SystemDirectory, "netsh.exe");
                    psi.Arguments = "wlan show networks mode=ssid";
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    using (Process p = Process.Start(psi))
                    {
                        string text = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(6000);
                        foreach (Match m in Regex.Matches(text, @"(?m)^\s*SSID\s+\d+\s*:\s*([^\r\n]*)"))
                        {
                            string ssid = m.Groups[1].Value.Trim();
                            if (!string.IsNullOrEmpty(ssid)) AddUnique(result, ssid);
                        }
                    }
                }
                catch { }
            }
            return result;
        }

        /// <summary>Targeted scan on one adapter for one configured SSID (fast, stops as soon as found/complete).</summary>
        public bool ScanForSsid(string adapterAlias, string targetSsid, int timeoutMs, out int elapsedMs, out string error)
        {
            return WlanNative.ScanForSsid(adapterAlias, targetSsid, timeoutMs, out elapsedMs, out error);
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (!string.IsNullOrEmpty(value) && !list.Contains(value)) list.Add(value);
        }

        /// <summary>Disconnects the given wireless adapter using netsh wlan disconnect.</summary>
        public bool Disconnect(string adapterAlias, out string message)
        {
            message = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe");
                psi.Arguments = string.Format("wlan disconnect interface=\"{0}\"", adapterAlias);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(8000);
                    message = ("netsh: " + (stdout + " " + stderr)).Replace("\r", " ").Replace("\n", " ").Trim();
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                message = "netsh disconnect failed: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Connects the given adapter to a saved profile and waits until the SSID matches expectedSsid.
        /// Uses netsh wlan connect (Windows supplies the saved password).
        /// </summary>
        public bool Connect(string adapterAlias, string profileName, string expectedSsid, int timeoutMs, out string message)
        {
            message = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe");
                psi.Arguments = string.Format("wlan connect name=\"{0}\" interface=\"{1}\"", profileName, adapterAlias);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(8000);
                    message = ("netsh: " + (stdout + " " + stderr)).Replace("\r", " ").Replace("\n", " ").Trim();
                }
            }
            catch (Exception ex)
            {
                message = "netsh launch failed: " + ex.Message;
                return false;
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(700);
                string diag;
                string ssid = GetSsid(adapterAlias, out diag);
                if (string.Equals(ssid, expectedSsid, StringComparison.Ordinal))
                {
                    message += string.Format(" | connected to \"{0}\" after {1} ms", expectedSsid, sw.ElapsedMilliseconds);
                    return true;
                }
            }
            message += string.Format(" | timeout waiting for SSID \"{0}\" on {1}", expectedSsid, adapterAlias);
            return false;
        }
    }
}