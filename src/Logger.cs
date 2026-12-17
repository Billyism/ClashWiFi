using System;
using System.IO;
using System.Text;

namespace ClashWifi
{
    /// <summary>
    /// Tiny append-only logger with a single file: when the file would exceed LogMaxBytes it is reset.
    /// </summary>
    public sealed class Logger
    {
        private readonly object _lock = new object();
        private readonly AppConfig _cfg;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public Logger(AppConfig cfg)
        {
            _cfg = cfg;
            try { Directory.CreateDirectory(_cfg.LogDir); } catch { }
        }

        public string LogDir { get { return _cfg.LogDir; } }
        public string LogFile { get { return _cfg.LogFile; } }

        public void Info(string message) { Write("INFO ", message); }
        public void Warn(string message) { Write("WARN ", message); }
        public void Error(string message) { Write("ERROR", message); }

        public void Error(string message, Exception ex)
        {
            Write("ERROR", message + (ex == null ? "" : " :: " + ex.GetType().Name + ": " + ex.Message));
        }

        private void Write(string level, string message)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] {2}{3}",
                DateTime.Now, level, message, Environment.NewLine);
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(_cfg.LogDir);
                    byte[] bytes = Utf8NoBom.GetBytes(line);
                    FileInfo fi = new FileInfo(_cfg.LogFile);
                    if (fi.Exists && fi.Length + bytes.Length > _cfg.LogMaxBytes)
                    {
                        // Single log file: reset instead of keeping rotated copies.
                        fi.Delete();
                    }
                    File.AppendAllText(_cfg.LogFile, line, Utf8NoBom);
                }
                catch
                {
                    // Logging must never crash the app.
                }
            }
        }

        /// <summary>Removes any old rotated log files left over from previous versions.</summary>
        public void CleanupOldLogs()
        {
            lock (_lock)
            {
                try
                {
                    if (!Directory.Exists(_cfg.LogDir)) return;
                    foreach (string path in Directory.GetFiles(_cfg.LogDir, "ClashWifi.log*"))
                    {
                        if (!string.Equals(path, _cfg.LogFile, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(path); } catch { }
                        }
                    }
                }
                catch { }
            }
        }
    }
}