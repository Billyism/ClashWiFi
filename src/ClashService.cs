using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClashWifi
{
    public sealed class HttpResult
    {
        public int StatusCode;
        public string Body;
        public bool TransportOk;
        public string Error;
    }

    /// <summary>
    /// Talks to the mihomo external controller (default 127.0.0.1:9090).
    /// Endpoint + secret are read from Clash Verge's generated clash-verge.yaml on every call.
    /// </summary>
    public sealed class ClashService
    {
        private readonly AppConfig _cfg;
        private readonly Logger _log;

        public ClashService(AppConfig cfg, Logger log) { _cfg = cfg; _log = log; }

        public string Controller { get; private set; }
        public string Secret { get; private set; }

        public void LoadEndpoint()
        {
            string address = _cfg.ClashController ?? "";
            string secret = _cfg.ClashSecret ?? "";
            if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(secret))
            {
                string fileAddress = "127.0.0.1:9090";
                string fileSecret = "";
                try
                {
                    string text = ReadTextShared(_cfg.RuntimeConfigFile);
                    Match m = Regex.Match(text, @"(?m)^external-controller:\s*([^\s#]+)");
                    if (m.Success) fileAddress = m.Groups[1].Value.Trim().Trim('\'', '"');
                    Match s = Regex.Match(text, @"(?m)^secret:\s*([^\s#]+)");
                    if (s.Success) fileSecret = s.Groups[1].Value.Trim().Trim('\'', '"');
                }
                catch (Exception ex)
                {
                    _log.Warn("Read clash-verge.yaml endpoint failed, using default 127.0.0.1:9090: " + ex.Message);
                }
                if (string.IsNullOrEmpty(address)) address = fileAddress;
                if (string.IsNullOrEmpty(secret)) secret = fileSecret;
            }
            if (address.StartsWith("0.0.0.0:")) address = "127.0.0.1:" + address.Substring("0.0.0.0:".Length);
            if (address.StartsWith(":")) address = "127.0.0.1" + address;
            if (!address.StartsWith("http://") && !address.StartsWith("https://")) address = "http://" + address;
            Controller = address.TrimEnd('/');
            Secret = secret;
        }

        public string BaseUrl
        {
            get { if (Controller == null) LoadEndpoint(); return Controller; }
        }

        public HttpResult Request(string method, string path, string jsonBody)
        {
            return Request(method, path, jsonBody, _cfg.HttpTimeoutMs);
        }

        public HttpResult Request(string method, string path, string jsonBody, int timeoutMs)
        {
            LoadEndpoint();
            HttpResult res = new HttpResult();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Controller + path);
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = false;
                req.ContentType = "application/json; charset=utf-8";
                if (!string.IsNullOrEmpty(Secret)) req.Headers[HttpRequestHeader.Authorization] = "Bearer " + Secret;
                if (jsonBody != null)
                {
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
                    req.ContentLength = bodyBytes.Length;
                    using (Stream rs = req.GetRequestStream()) rs.Write(bodyBytes, 0, bodyBytes.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    res.TransportOk = true;
                    res.StatusCode = (int)resp.StatusCode;
                    res.Body = ReadResponse(resp);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    res.TransportOk = true;
                    res.StatusCode = (int)resp.StatusCode;
                    try { res.Body = ReadResponse(resp); } catch { }
                    resp.Close();
                }
                else
                {
                    res.TransportOk = false;
                    res.Error = wex.Status.ToString() + ": " + wex.Message;
                }
            }
            catch (Exception ex)
            {
                res.TransportOk = false;
                res.Error = ex.GetType().Name + ": " + ex.Message;
            }
            return res;
        }

        private static string ReadResponse(HttpWebResponse resp)
        {
            using (Stream s = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        /// <summary>True if the controller answers GET /configs with 200.</summary>
        public bool Ping(out string detail)
        {
            HttpResult r = Request("GET", "/configs", null);
            if (r.TransportOk && r.StatusCode == 200) { detail = "OK"; return true; }
            detail = r.TransportOk ? ("HTTP " + r.StatusCode + " " + Truncate(r.Body, 200)) : r.Error;
            return false;
        }

        /// <summary>Detects Zero profile by looking for the "Zero" proxy key in GET /proxies.</summary>
        public bool IsZeroLive()
        {
            HttpResult r = Request("GET", "/proxies", null);
            EnsureOk(r, "GET /proxies");
            string marker = _cfg.ZeroProxyMarker;
            if (string.IsNullOrEmpty(marker)) marker = ProfileStore.DetectFirstProxyName(_cfg.ZeroProfilePath);
            if (string.IsNullOrEmpty(marker)) marker = "Zero";
            return Regex.IsMatch(r.Body, "\"" + Regex.Escape(marker) + "\"\\s*:\\s*\\{");
        }

        /// <summary>Gets the live tun object from GET /configs.</summary>
        public Dictionary<string, object> GetTunObject()
        {
            HttpResult r = Request("GET", "/configs", null);
            EnsureOk(r, "GET /configs");
            Dictionary<string, object> root = MiniJson.Parse(r.Body) as Dictionary<string, object>;
            if (root == null) throw new InvalidOperationException("Unexpected /configs response.");
            object tunObj;
            if (!root.TryGetValue("tun", out tunObj)) throw new InvalidOperationException("/configs has no tun object.");
            Dictionary<string, object> tun = tunObj as Dictionary<string, object>;
            if (tun == null) throw new InvalidOperationException("/configs tun is not an object.");
            return tun;
        }

        public bool GetTunEnabled()
        {
            Dictionary<string, object> tun = GetTunObject();
            object v;
            if (tun.TryGetValue("enable", out v) && v is bool) return (bool)v;
            return false;
        }

        /// <summary>Flips only tun.enable, preserving every other tun field (stack, dns-hijack, mtu, ...).</summary>
        public void SetTun(bool enable)
        {
            Dictionary<string, object> tun = GetTunObject();
            tun["enable"] = enable;
            Dictionary<string, object> wrapper = new Dictionary<string, object>();
            wrapper["tun"] = tun;
            HttpResult r = Request("PATCH", "/configs", MiniJson.Serialize(wrapper));
            EnsureOk(r, "PATCH /configs (tun)");
            bool actual = GetTunEnabled();
            if (actual != enable) throw new InvalidOperationException("TUN state did not change to " + enable + " (still " + actual + ").");
        }

        /// <summary>Hot-reloads the whole kernel config from raw YAML text (bypasses SAFE_PATHS).</summary>
        public void ReloadPayload(string yamlText)
        {
            if (string.IsNullOrEmpty(yamlText)) throw new ArgumentException("Empty payload.");
            Dictionary<string, object> wrapper = new Dictionary<string, object>();
            wrapper["payload"] = yamlText;
            // A full payload PUT makes mihomo rebuild the whole config (100+ proxies), which often takes
            // longer than the normal 5 s API timeout. Give reload its own generous timeout.
            int reloadTimeoutMs = Math.Max(_cfg.HttpTimeoutMs, 30000);
            HttpResult r = Request("PUT", "/configs?force=true", MiniJson.Serialize(wrapper), reloadTimeoutMs);
            if (!r.TransportOk && r.Error != null && r.Error.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // The controller may still be applying the reload after the client gave up; wait for it
                // to come back instead of falsely reporting failure.
                _log.Warn("PUT /configs 等待超时，继续确认内核是否已完成重载...");
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(1000);
                    string detail;
                    try { if (Ping(out detail)) return; }
                    catch { }
                }
            }
            EnsureOk(r, "PUT /configs payload");
        }

        private static void EnsureOk(HttpResult r, string what)
        {
            if (!r.TransportOk) throw new InvalidOperationException(what + " transport error: " + r.Error);
            if (r.StatusCode < 200 || r.StatusCode >= 300)
                throw new InvalidOperationException(what + " failed: HTTP " + r.StatusCode + " " + Truncate(r.Body, 300));
        }

        internal static string ReadTextShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
            {
                return sr.ReadToEnd();
            }
        }

        private static string Truncate(string s, int max)
        {
            if (s == null) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}