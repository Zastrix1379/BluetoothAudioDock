using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BatteryBar
{
    internal enum BarPlacement { Taskbar, Above, TrayOnly }
    internal enum ThemePreference { System, Light, Dark }

    internal sealed class Preferences
    {
        internal static readonly int[] Intervals = { 1, 3, 5, 10, 15 };
        internal static readonly int[] LowLevels = { 10, 15, 20, 25, 30 };
        internal const int ShownLimit = 3;
        private const string SettingsKey = @"Software\BluetoothAudioDock";
        private const string LegacyDeskBarKey = @"Software\DeskBar";
        private const string LegacySettingsKey = @"Software\BatteryBarDeviceEdition";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "BluetoothAudioDock";

        private readonly bool demo;
        internal int Interval = 5;
        internal int LowLevel = 20;
        internal BarPlacement Placement = BarPlacement.Taskbar;
        internal ThemePreference Theme = ThemePreference.System;
        internal bool RunOnLogin;
        internal string[] PinnedDevices = new string[0];
        internal string[] ShownDevices = new string[0];
        internal string[] HiddenDevices = new string[0];
        internal bool LowAlert = true, FullAlert = true;
        internal string AudioDeviceId = "";
        internal string AudioDeviceName = "";
        internal bool AudioAutoReconnect = true;
        internal bool AudioAutoConnectOnStart = true;
        internal bool AudioHeadsetOnly = true;

        private readonly Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DeviceKind> icons = new Dictionary<string, DeviceKind>(StringComparer.OrdinalIgnoreCase);

        internal static bool IsLightTaskbar()
        {
            try
            {
                return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme", 1), 1);
            }
            catch (Exception) { return false; }
        }

        internal static bool IsLightApps()
        {
            try
            {
                return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1), 1);
            }
            catch (Exception) { return true; }
        }

        internal Preferences(bool demo)
        {
            this.demo = demo;
            if (demo) return;
            try
            {
                using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(SettingsKey)
                    ?? Registry.CurrentUser.OpenSubKey(LegacyDeskBarKey)
                    ?? Registry.CurrentUser.OpenSubKey(LegacySettingsKey))
                {
                    if (settings != null)
                    {
                        PinnedDevices = settings.GetValue("PinnedDevices") as string[] ?? new string[0];
                        ShownDevices = settings.GetValue("ShownDevices") as string[] ?? new string[0];
                        HiddenDevices = settings.GetValue("HiddenDevices") as string[] ?? new string[0];
                        foreach (string entry in settings.GetValue("Aliases") as string[] ?? new string[0])
                        {
                            int split = entry.IndexOf('\t');
                            if (split > 0 && split < entry.Length - 1) aliases[entry.Substring(0, split)] = entry.Substring(split + 1);
                        }
                        foreach (string entry in settings.GetValue("Icons") as string[] ?? new string[0])
                        {
                            int split = entry.IndexOf('\t');
                            DeviceKind kind;
                            if (split > 0 && split < entry.Length - 1 && Enum.TryParse(entry.Substring(split + 1), out kind))
                                icons[entry.Substring(0, split)] = kind;
                        }
                        string alerts = Convert.ToString(settings.GetValue("Alerts", "1|1"), CultureInfo.InvariantCulture) ?? "1|1";
                        string[] flags = alerts.Split('|');
                        if (flags.Length == 2)
                        {
                            LowAlert = flags[0] != "0";
                            FullAlert = flags[1] != "0";
                        }
                        AudioDeviceId = Convert.ToString(settings.GetValue("AudioDeviceId", ""), CultureInfo.InvariantCulture) ?? "";
                        AudioDeviceName = Convert.ToString(settings.GetValue("AudioDeviceName", ""), CultureInfo.InvariantCulture) ?? "";
                        string audioFlags = Convert.ToString(settings.GetValue("AudioFlags", "1|1|1"), CultureInfo.InvariantCulture) ?? "1|1|1";
                        string[] audioParts = audioFlags.Split('|');
                        if (audioParts.Length >= 2)
                        {
                            AudioAutoReconnect = audioParts[0] != "0";
                            AudioAutoConnectOnStart = audioParts[1] != "0";
                            AudioHeadsetOnly = audioParts.Length >= 3 ? audioParts[2] != "0" : true;
                        }
                        int themeVal;
                        if (int.TryParse(Convert.ToString(settings.GetValue("Theme", "0"), CultureInfo.InvariantCulture), out themeVal) &&
                            themeVal >= 0 && themeVal <= 2)
                            Theme = (ThemePreference)themeVal;

                        string[] fields = (Convert.ToString(settings.GetValue("Display", ""), CultureInfo.InvariantCulture) ?? "").Split('|');
                        int interval, lowLevel, placement;
                        if (fields.Length == 3 && int.TryParse(fields[0], out interval) &&
                            int.TryParse(fields[1], out lowLevel) && int.TryParse(fields[2], out placement) &&
                            Array.IndexOf(Intervals, interval) >= 0 && Array.IndexOf(LowLevels, lowLevel) >= 0 &&
                            placement >= 0 && placement <= 2)
                        {
                            Interval = interval;
                            LowLevel = lowLevel;
                            Placement = (BarPlacement)placement;
                        }
                    }
                }

                string launch;
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey))
                    launch = run == null ? null : run.GetValue(RunName) as string;
                RunOnLogin = launch != null;
                if (RunOnLogin)
                {
                    string currentPath = Application.ExecutablePath;
                    string savedPath = launch.Trim('"');
                    if (!string.Equals(savedPath, currentPath, StringComparison.OrdinalIgnoreCase))
                        SetRunOnLogin(true);
                }
            }
            catch (Exception) { }
        }

        private void Write(string name, object value, RegistryValueKind kind)
        {
            if (demo) return;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                key.SetValue(name, value, kind);
        }

        internal void SaveDisplay(int interval, int lowLevel, BarPlacement placement)
        {
            Write("Display", string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}", interval, lowLevel, (int)placement), RegistryValueKind.String);
            Interval = interval;
            LowLevel = lowLevel;
            Placement = placement;
        }

        internal void SaveTheme(ThemePreference theme)
        {
            Write("Theme", ((int)theme).ToString(CultureInfo.InvariantCulture), RegistryValueKind.String);
            Theme = theme;
        }

        internal void SavePinnedDevices(string[] ids)
        {
            Write("PinnedDevices", ids, RegistryValueKind.MultiString);
            PinnedDevices = ids;
        }

        internal void SaveAlerts(bool low, bool full)
        {
            Write("Alerts", (low ? "1" : "0") + "|" + (full ? "1" : "0"), RegistryValueKind.String);
            LowAlert = low;
            FullAlert = full;
        }

        internal void SaveAudioSettings(string deviceId, string deviceName, bool autoReconnect, bool autoConnectOnStart, bool headsetOnly)
        {
            AudioDeviceId = deviceId ?? "";
            AudioDeviceName = deviceName ?? "";
            AudioAutoReconnect = autoReconnect;
            AudioAutoConnectOnStart = autoConnectOnStart;
            AudioHeadsetOnly = headsetOnly;
            Write("AudioDeviceId", AudioDeviceId, RegistryValueKind.String);
            Write("AudioDeviceName", AudioDeviceName, RegistryValueKind.String);
            Write("AudioFlags", (autoReconnect ? "1" : "0") + "|" + (autoConnectOnStart ? "1" : "0") + "|" + (headsetOnly ? "1" : "0"), RegistryValueKind.String);
        }

        internal bool IsShown(string id) { return Contains(ShownDevices, id); }
        internal bool IsHidden(string id) { return Contains(HiddenDevices, id); }

        private static bool Contains(string[] list, string id)
        {
            return id != null && list.Any(item => string.Equals(item, id, StringComparison.OrdinalIgnoreCase));
        }

        private static string[] Toggle(string[] list, string id, bool on)
        {
            var result = list.Where(item => !string.Equals(item, id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (on) result.Add(id);
            return result.ToArray();
        }

        internal bool SetShown(string id, bool on)
        {
            string[] next = Toggle(ShownDevices, id, on);
            Write("ShownDevices", next, RegistryValueKind.MultiString);
            ShownDevices = next;
            return true;
        }

        internal void SetHidden(string id, bool on)
        {
            string[] next = Toggle(HiddenDevices, id, on);
            Write("HiddenDevices", next, RegistryValueKind.MultiString);
            HiddenDevices = next;
            if (on && IsShown(id)) SetShown(id, false);
        }

        internal string Alias(string id)
        {
            string name;
            return id != null && aliases.TryGetValue(id, out name) ? name : null;
        }

        internal void SetAlias(string id, string name)
        {
            name = (name ?? "").Replace("\t", " ").Trim();
            var next = new Dictionary<string, string>(aliases, StringComparer.OrdinalIgnoreCase);
            if (name.Length == 0) next.Remove(id);
            else next[id] = name;
            Write("Aliases", next.Select(pair => pair.Key + "\t" + pair.Value).ToArray(), RegistryValueKind.MultiString);
            aliases.Clear();
            foreach (var pair in next) aliases[pair.Key] = pair.Value;
        }

        internal DeviceKind? Icon(string id)
        {
            DeviceKind kind;
            return id != null && icons.TryGetValue(id, out kind) ? kind : (DeviceKind?)null;
        }

        internal void SetIcon(string id, DeviceKind? kind)
        {
            var next = new Dictionary<string, DeviceKind>(icons, StringComparer.OrdinalIgnoreCase);
            if (!kind.HasValue) next.Remove(id);
            else next[id] = kind.Value;
            Write("Icons", next.Select(pair => pair.Key + "\t" + pair.Value).ToArray(), RegistryValueKind.MultiString);
            icons.Clear();
            foreach (var pair in next) icons[pair.Key] = pair.Value;
        }

        internal Reading Present(Reading reading)
        {
            string alias = Alias(reading.Id);
            DeviceKind? icon = Icon(reading.Id);
            if (alias == null && !icon.HasValue) return reading;
            return new Reading(reading, alias ?? reading.Name, icon ?? reading.Kind);
        }

        internal void SetRunOnLogin(bool enabled)
        {
            if (demo) return;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue(RunName, false);
            }
            RunOnLogin = enabled;
        }
    }
}
