using System;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ClashWifi
{
    /// <summary>Read-only checks for the USB Wi-Fi IPv4 state, the 10.0.0.0/8 route and Zero reachability.</summary>
    public sealed class RouteGuard
    {
        private readonly AppConfig _cfg;

        public RouteGuard(AppConfig cfg) { _cfg = cfg; }

        public bool TryGetIpv4(string adapterAlias, out string ip, out string gateway)
        {
            ip = null;
            gateway = null;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (!string.Equals(ni.Name, adapterAlias, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ni.OperationalStatus != OperationalStatus.Up) return false;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = ua.Address.ToString();
                        if (s.StartsWith("169.254.") || s.StartsWith("127.")) continue;
                        ip = s;
                        break;
                    }
                    foreach (GatewayIPAddressInformation ga in props.GatewayAddresses)
                    {
                        if (ga.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (ga.Address.ToString() == "0.0.0.0") continue;
                        gateway = ga.Address.ToString();
                        break;
                    }
                    return ip != null;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Checks whether the IPv4 routing table has 10.0.0.0/8 via the given interface IP.</summary>
        public bool HasRoute10(string interfaceIp, out string matchedLine)
        {
            matchedLine = null;
            if (string.IsNullOrEmpty(interfaceIp)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = System.IO.Path.Combine(Environment.SystemDirectory, "route.exe");
                psi.Arguments = "print -4";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    string[] lines = output.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                    foreach (string line in lines)
                    {
                        string[] tok = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (tok.Length < 5) continue;
                        if (tok[0] != _cfg.RouteDestination || tok[1] != _cfg.RouteMask) continue;
                        if (string.Equals(tok[3], interfaceIp, StringComparison.Ordinal))
                        {
                            matchedLine = line.Trim();
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public bool TcpProbe(string host, int port, int timeoutMs)
        {
            TcpClient client = new TcpClient();
            try
            {
                IAsyncResult ar = client.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                client.EndConnect(ar);
                return true;
            }
            catch { return false; }
            finally { try { client.Close(); } catch { } }
        }
    }
}