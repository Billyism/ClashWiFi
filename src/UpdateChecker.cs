using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ClashWifi
{
    public sealed class UpdateCheckResult
    {
        public bool Success;
        public bool UpdateAvailable;
        public string CurrentVersion;
        public string LatestVersion;
        public string Notes;
        public string ReleaseUrl;
        public string DownloadUrl;
        public string SourceUrl;
        public bool UsedDirectAuthenticated;
        public string Error;
    }

    /// <summary>
    /// Checks the latest ClashWiFi version from a manifest kept on GitHub (main branch).
    /// Supports a configurable GitHub mirror prefix because GitHub is often slow/unreachable in China.
    /// Manifest URL: https://raw.githubusercontent.com/Billyism/ClashWiFi/main/latest.json
    /// </summary>
    public static class UpdateChecker
    {
        public const string RepoOwner = "Billyism";
        public const string RepoName = "ClashWiFi";
        public const string ManifestUrl = "https://raw.githubusercontent.com/Billyism/ClashWiFi/main/latest.json";

        static UpdateChecker()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        /// <summary>
        /// Applies a mirror address to an original GitHub URL.
        /// If mirror contains "{url}", the placeholder is replaced; otherwise the mirror is used as a prefix
        /// (a trailing slash is added automatically when missing). Empty mirror returns the original URL.
        /// </summary>
        public static string BuildMirrorUrl(string mirror, string originalUrl)
        {
            if (string.IsNullOrEmpty(originalUrl)) return originalUrl;
            string m = (mirror ?? "").Trim();
            if (m.Length == 0) return originalUrl;
            if (m.IndexOf("{url}", StringComparison.OrdinalIgnoreCase) >= 0)
                return Regex.Replace(m, "\\{url\\}", originalUrl, RegexOptions.IgnoreCase);
            if (!m.EndsWith("/")) m += "/";
            return m + originalUrl;
        }

        public static string NormalizeVersion(string version)
        {
            string v = (version ?? "").Trim();
            if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase)) v = v.Substring(1);
            Match m = Regex.Match(v, @"^\d+(?:\.\d+)*");
            return m.Success ? m.Value : v;
        }

        /// <summary>Returns positive when a &gt; b, negative when a &lt; b, zero when equal.</summary>
        public static int CompareVersions(string a, string b)
        {
            string na = NormalizeVersion(a);
            string nb = NormalizeVersion(b);
            string[] pa = na.Split('.');
            string[] pb = nb.Split('.');
            int count = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < count; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        public static UpdateCheckResult Check(AppConfig cfg, Logger log)
        {
            UpdateCheckResult result = new UpdateCheckResult();
            result.CurrentVersion = AppInfo.Version;
            string mirror = (cfg.UpdateMirror ?? "").Trim();
            string token = (cfg.UpdateToken ?? "").Trim();
            List<string> errors = new List<string>();

            List<Candidate> candidates = new List<Candidate>();
            if (mirror.Length > 0)
            {
                candidates.Add(new Candidate(BuildMirrorUrl(mirror, ManifestUrl), false, "mirror"));
            }
            if (token.Length > 0)
            {
                candidates.Add(new Candidate(ManifestUrl, true, "direct+token"));
            }
            if (mirror.Length > 0 || token.Length == 0)
            {
                candidates.Add(new Candidate(ManifestUrl, false, "direct"));
            }

            foreach (Candidate c in candidates)
            {
                string error;
                UpdateCheckResult parsed = TryFetchAndParse(c, token, out error);
                if (parsed != null)
                {
                    parsed.UsedDirectAuthenticated = c.AllowAuth && token.Length > 0;
                    if (log != null) log.Info("检查更新成功: 来源=" + c.Label + "，最新=" + parsed.LatestVersion + "，当前=" + parsed.CurrentVersion);
                    return parsed;
                }
                errors.Add(c.Label + ": " + error);
                if (log != null) log.Warn("检查更新候选源失败（" + c.Label + "）: " + error);
            }

            result.Success = false;
            result.Error = errors.Count > 0 ? string.Join("；", errors.ToArray()) : "没有可用的更新源";
            return result;
        }

        private sealed class Candidate
        {
            public string Url;
            public bool AllowAuth;
            public string Label;
            public Candidate(string url, bool allowAuth, string label) { Url = url; AllowAuth = allowAuth; Label = label; }
        }

        private static UpdateCheckResult TryFetchAndParse(Candidate candidate, string token, out string error)
        {
            error = null;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(candidate.Url);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.KeepAlive = false;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = "ClashWiFi/" + AppInfo.Version;
                req.Accept = "application/json, text/plain, */*";
                if (candidate.AllowAuth && !string.IsNullOrEmpty(token))
                {
                    req.Headers[HttpRequestHeader.Authorization] = "token " + token;
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code < 200 || code >= 300)
                    {
                        error = "HTTP " + code;
                        return null;
                    }
                    string body;
                    using (Stream s = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                    {
                        body = sr.ReadToEnd();
                    }
                    return ParseManifest(body, candidate.Url, out error);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    try { resp.Close(); } catch { }
                    error = "HTTP " + code;
                }
                else
                {
                    error = wex.Status + ": " + wex.Message;
                }
                return null;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        public static UpdateCheckResult ParseManifest(string body, string sourceUrl, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(body))
            {
                error = "响应为空";
                return null;
            }
            string text = body.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            Dictionary<string, object> root;
            try { root = MiniJson.Parse(text) as Dictionary<string, object>; }
            catch (Exception ex) { error = "解析更新清单失败: " + ex.Message; return null; }
            if (root == null) { error = "更新清单不是 JSON 对象"; return null; }

            object vObj;
            if (!root.TryGetValue("version", out vObj) || vObj == null)
            {
                error = "更新清单缺少 version";
                return null;
            }
            string latestRaw = Convert.ToString(vObj);
            string latest = NormalizeVersion(latestRaw);
            if (latest.Length == 0)
            {
                error = "更新清单 version 为空";
                return null;
            }

            UpdateCheckResult result = new UpdateCheckResult();
            result.Success = true;
            result.CurrentVersion = NormalizeVersion(AppInfo.Version);
            result.LatestVersion = latest;
            result.Notes = GetString(root, "notes");
            result.SourceUrl = sourceUrl;
            result.ReleaseUrl = GetString(root, "releaseUrl");
            if (string.IsNullOrEmpty(result.ReleaseUrl))
                result.ReleaseUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/tag/v" + latest;
            result.DownloadUrl = GetString(root, "downloadUrl");
            if (string.IsNullOrEmpty(result.DownloadUrl))
                result.DownloadUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/v" + latest + "/ClashWiFi-Setup-" + latest + ".exe";
            result.UpdateAvailable = CompareVersions(latest, AppInfo.Version) > 0;
            return result;
        }

        private static string GetString(Dictionary<string, object> root, string key)
        {
            object v;
            if (root == null || !root.TryGetValue(key, out v) || v == null) return "";
            return Convert.ToString(v).Trim();
        }
    }
}