using System;
using Microsoft.Win32;

namespace ClashWifi
{
    /// <summary>Manages per-user auto start via HKCU Run registry value.</summary>
    public static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ClashWiFi";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key == null) return false;
                    object v = key.GetValue(ValueName);
                    return v is string && !string.IsNullOrEmpty(((string)v).Trim());
                }
            }
            catch { return false; }
        }

        public static void SetEnabled(bool enabled, string exePath)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) throw new InvalidOperationException("无法打开注册表启动项。");
                if (enabled)
                {
                    if (string.IsNullOrEmpty(exePath)) throw new InvalidOperationException("当前程序路径为空。");
                    key.SetValue(ValueName, "\"" + exePath + "\"", RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(ValueName, false);
                }
            }
        }
    }
}