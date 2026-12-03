using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace EDAccountSwitcher.Core
{
    public sealed class LocFixConfig
    {
        public const int CurrentConfigVersion = 1;
        public const int OverlayWidth = 296;
        public const int OverlayHeight = 340;
        public const int OverlayMargin = 16;

        public const string ConfigFileName = "ed_loc_config.ini";
        public const string HookDllFileName = "DINPUT8.dll";
        public const string LegacyHookDllFileName = "XINPUT9_1_0.dll";
        public const string LocPatchFileName = "ed_loc_patch.json";
        public const string RawPatchFileName = "ed_raw_patch.json";
        public const string CustomFontsFileName = "ed_custom_fonts.gfx";
        public const string EnPackFileName = "ed_loc_en.bin";
        public const string RuPackFileName = "ed_loc_ru.bin";
        public const string LogFileName = "ed_cyrillic_font.log";

        public int ConfigVersion { get; set; } = CurrentConfigVersion;
        public bool EnableLoc { get; set; } = true;
        public bool EnableRaw { get; set; } = true;
        public bool AutoRuOnly { get; set; } = true;
        public bool UiFovFix { get; set; } = true;
        public double UiFovCurve { get; set; } = 0.15;
        public bool UiLangEn { get; set; } = false;
        public bool CustomFonts { get; set; } = false;
        public bool DisableFontFix { get; set; } = false;
        /// <summary> 0 = Auto, 1 = RU, 2 = EN </summary>
        public int OverlayLang { get; set; } = 0;
        public bool DebugDump { get; set; } = false;
        public int OverlayX { get; set; } = 16;
        public int OverlayY { get; set; } = 16;
        /// <summary> Win32 virtual key code (default 117 = VK_F6). </summary>
        public int HotkeyVk { get; set; } = 0x75;

        /// <summary> Per-plugin enabled states persisted as plugin_&lt;id&gt;=0|1. </summary>
        public Dictionary<string, bool> PluginStates { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary> Per-plugin hotkeys persisted as hotkey_plugin_&lt;id&gt;=&lt;vk&gt; (8..254). </summary>
        public Dictionary<string, int> PluginHotkeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool GetPluginEnabled(string pluginId, bool defaultEnabled)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
                return defaultEnabled;

            return PluginStates.TryGetValue(pluginId.Trim(), out bool enabled)
                ? enabled
                : defaultEnabled;
        }

        public void SetPluginEnabled(string pluginId, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
                return;

            PluginStates[pluginId.Trim()] = enabled;
        }

        public int? GetPluginHotkey(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
                return null;

            return PluginHotkeys.TryGetValue(pluginId.Trim(), out int vk) && vk >= 8 && vk <= 254
                ? vk
                : null;
        }

        public void SetPluginHotkey(string pluginId, int? vk)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
                return;

            string trimmed = pluginId.Trim();
            if (vk.HasValue && vk.Value >= 8 && vk.Value <= 254)
                PluginHotkeys[trimmed] = vk.Value;
            else
                PluginHotkeys.Remove(trimmed);
        }

        public static LocFixConfig CreateDefault() => new();

        public static LocFixConfig Parse(string content)
        {
            var cfg = new LocFixConfig();
            if (string.IsNullOrWhiteSpace(content))
                return cfg;

            foreach (string rawLine in content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    continue;

                int eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();

                switch (key)
                {
                    case "config_version":
                        if (TryParseInt(val, out int cfgVer) && cfgVer > 0) cfg.ConfigVersion = cfgVer;
                        break;
                    case "enable_loc":
                        if (TryParseInt(val, out int enableLoc)) cfg.EnableLoc = enableLoc != 0;
                        break;
                    case "enable_raw":
                        if (TryParseInt(val, out int enableRaw)) cfg.EnableRaw = enableRaw != 0;
                        break;
                    case "auto_ru_only":
                        if (TryParseInt(val, out int autoRu)) cfg.AutoRuOnly = autoRu != 0;
                        break;
                    case "ui_fov_fix":
                        if (TryParseInt(val, out int fovFix)) cfg.UiFovFix = fovFix != 0;
                        break;
                    case "ui_fov_curve":
                        if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double curve) &&
                            curve >= 0.0 && curve <= 0.6)
                        {
                            cfg.UiFovCurve = Math.Round(curve, 3);
                        }
                        break;
                    case "ui_lang_en":
                        if (TryParseInt(val, out int uiLangEn)) cfg.UiLangEn = uiLangEn != 0;
                        break;
                    case "custom_fonts":
                        if (TryParseInt(val, out int customFonts)) cfg.CustomFonts = customFonts != 0;
                        break;
                    case "disable_font_fix":
                        if (TryParseInt(val, out int disableFontFix)) cfg.DisableFontFix = disableFontFix != 0;
                        break;
                    case "overlay_lang":
                        if (TryParseInt(val, out int ovLang) && ovLang >= 0 && ovLang <= 2)
                            cfg.OverlayLang = ovLang;
                        else if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase))
                            cfg.OverlayLang = 0;
                        else if (string.Equals(val, "ru", StringComparison.OrdinalIgnoreCase))
                            cfg.OverlayLang = 1;
                        else if (string.Equals(val, "en", StringComparison.OrdinalIgnoreCase))
                            cfg.OverlayLang = 2;
                        break;
                    case "debug_dump":
                        if (TryParseInt(val, out int debugDump)) cfg.DebugDump = debugDump != 0;
                        break;
                    case "overlay_x":
                        if (TryParseInt(val, out int ox)) cfg.OverlayX = ox;
                        break;
                    case "overlay_y":
                        if (TryParseInt(val, out int oy)) cfg.OverlayY = oy;
                        break;
                    case "hotkey_vk":
                        if (TryParseInt(val, out int vk) && vk >= 8 && vk <= 254)
                            cfg.HotkeyVk = vk;
                        break;
                    default:
                        if (key.StartsWith("plugin_", StringComparison.Ordinal) && key.Length > "plugin_".Length)
                        {
                            string pluginId = key.Substring("plugin_".Length).Trim();
                            if (pluginId.Length > 0 && TryParseInt(val, out int pVal))
                                cfg.PluginStates[pluginId] = pVal != 0;
                        }
                        else if (key.StartsWith("hotkey_plugin_", StringComparison.Ordinal) && key.Length > "hotkey_plugin_".Length)
                        {
                            string pluginId = key.Substring("hotkey_plugin_".Length).Trim();
                            if (pluginId.Length > 0 && TryParseInt(val, out int pVk) && pVk >= 8 && pVk <= 254)
                                cfg.PluginHotkeys[pluginId] = pVk;
                        }
                        break;
                }
            }

            return cfg;
        }

        public string Serialize()
        {
            double clampedCurve = Math.Clamp(UiFovCurve, 0.0, 0.6);
            int clampedOverlayLang = Math.Clamp(OverlayLang, 0, 2);
            int clampedVk = Math.Clamp(HotkeyVk, 8, 254);

            var sb = new StringBuilder();
            sb.Append("config_version=").Append(CurrentConfigVersion).Append('\n');
            sb.Append("enable_loc=").Append(EnableLoc ? 1 : 0).Append('\n');
            sb.Append("enable_raw=").Append(EnableRaw ? 1 : 0).Append('\n');
            sb.Append("auto_ru_only=").Append(AutoRuOnly ? 1 : 0).Append('\n');
            sb.Append("ui_fov_fix=").Append(UiFovFix ? 1 : 0).Append('\n');
            sb.Append("ui_fov_curve=").Append(clampedCurve.ToString("0.000", CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("ui_lang_en=").Append(UiLangEn ? 1 : 0).Append('\n');
            sb.Append("custom_fonts=").Append(CustomFonts ? 1 : 0).Append('\n');
            sb.Append("disable_font_fix=").Append(DisableFontFix ? 1 : 0).Append('\n');
            sb.Append("overlay_lang=").Append(clampedOverlayLang).Append('\n');
            sb.Append("debug_dump=").Append(DebugDump ? 1 : 0).Append('\n');
            sb.Append("overlay_x=").Append(OverlayX).Append('\n');
            sb.Append("overlay_y=").Append(OverlayY).Append('\n');
            sb.Append("hotkey_vk=").Append(clampedVk).Append('\n');

            foreach (var kv in PluginStates.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                    sb.Append("plugin_").Append(kv.Key).Append('=').Append(kv.Value ? 1 : 0).Append('\n');
            }

            foreach (var kv in PluginHotkeys.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value >= 8 && kv.Value <= 254)
                    sb.Append("hotkey_plugin_").Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            }

            return sb.ToString();
        }

        public static LocFixConfig LoadFromDirectory(string productDir)
        {
            if (string.IsNullOrWhiteSpace(productDir))
                return CreateDefault();

            string path = Path.Combine(productDir, ConfigFileName);
            if (!File.Exists(path))
                return CreateDefault();

            try
            {
                return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch
            {
                return CreateDefault();
            }
        }

        public static bool SaveToDirectory(string productDir, LocFixConfig config, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(productDir) || !Directory.Exists(productDir))
            {
                error = "Product directory does not exist.";
                return false;
            }

            try
            {
                string path = Path.Combine(productDir, ConfigFileName);
                File.WriteAllText(path, config.Serialize(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool IsOurProxyDll(string dllPath)
        {
            if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return false;

            try
            {
                var info = FileVersionInfo.GetVersionInfo(dllPath);
                return string.Equals(info.ProductName, "ED RU FIX", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(info.CompanyName, "Gitveu", StringComparison.OrdinalIgnoreCase)
                    || (info.FileDescription?.Contains("Localization", StringComparison.OrdinalIgnoreCase) == true);
            }
            catch
            {
                return false;
            }
        }

        public static Version ReadInstalledVersion(string productDir)
        {
            if (string.IsNullOrWhiteSpace(productDir))
                return null;

            string dllPath = Path.Combine(productDir, HookDllFileName);
            if (!File.Exists(dllPath))
            {
                string legacyPath = Path.Combine(productDir, LegacyHookDllFileName);
                if (IsOurProxyDll(legacyPath))
                    dllPath = legacyPath;
                else
                    return null;
            }

            try
            {
                var info = FileVersionInfo.GetVersionInfo(dllPath);
                string raw = !string.IsNullOrWhiteSpace(info.ProductVersion)
                    ? info.ProductVersion
                    : info.FileVersion;

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    // Strip suffixes like "1.1.0 (ED 4.4.2.1)", "1.0.0+abc123", or "v1.0.0"
                    string clean = raw.Trim().TrimStart('v', 'V');
                    int space = clean.IndexOf(' ');
                    if (space > 0) clean = clean.Substring(0, space);
                    int plus = clean.IndexOf('+');
                    if (plus > 0) clean = clean.Substring(0, plus);
                    int dash = clean.IndexOf('-');
                    if (dash > 0) clean = clean.Substring(0, dash);
                    if (Version.TryParse(clean, out var parsed))
                        return new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build));
                }

                if (info.FileMajorPart > 0 || info.FileMinorPart > 0 || info.FileBuildPart > 0)
                    return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
            }
            catch { }

            return null;
        }

        public static LocFixInstallStatus InspectDirectory(string productDir)
        {
            if (string.IsNullOrWhiteSpace(productDir) || !Directory.Exists(productDir))
                return new LocFixInstallStatus(false, false, false, false, false, false, false, null);

            bool hasDinput = File.Exists(Path.Combine(productDir, HookDllFileName));
            bool hasOurLegacy = !hasDinput && IsOurProxyDll(Path.Combine(productDir, LegacyHookDllFileName));

            return new LocFixInstallStatus(
                HasHookDll: hasDinput || hasOurLegacy,
                HasConfigIni: File.Exists(Path.Combine(productDir, ConfigFileName)),
                HasLocPatch: File.Exists(Path.Combine(productDir, LocPatchFileName)),
                HasRawPatch: File.Exists(Path.Combine(productDir, RawPatchFileName)),
                HasCustomFonts: File.Exists(Path.Combine(productDir, CustomFontsFileName)),
                HasEnPack: File.Exists(Path.Combine(productDir, EnPackFileName)),
                HasRuPack: File.Exists(Path.Combine(productDir, RuPackFileName)),
                InstalledVersion: ReadInstalledVersion(productDir));
        }

        public static (int X, int Y) ComputeCornerPreset(string corner, int screenWidth, int screenHeight) =>
            ComputeCornerPreset(corner, 0, 0, screenWidth, screenHeight);

        public static (int X, int Y) ComputeCornerPreset(string corner, int left, int top, int screenWidth, int screenHeight)
        {
            int minX = left + OverlayMargin;
            int minY = top + OverlayMargin;
            int maxX = Math.Max(minX, left + screenWidth - OverlayWidth - OverlayMargin);
            int maxY = Math.Max(minY, top + screenHeight - OverlayHeight - OverlayMargin);

            return corner switch
            {
                "TopRight" => (maxX, minY),
                "BottomLeft" => (minX, maxY),
                "BottomRight" => (maxX, maxY),
                _ => (minX, minY)
            };
        }

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetKeyNameTextW(int lParam, StringBuilder lpString, int nSize);

        /// <summary>
        /// Formats a Win32 virtual-key code into a readable label using MapVirtualKeyW + GetKeyNameTextW
        /// (matching XINPUT9_1_0.dll's overlay display).
        /// </summary>
        public static string FormatVirtualKey(int vk)
        {
            if (vk >= 0x70 && vk <= 0x87)
                return "F" + (vk - 0x70 + 1);

            switch (vk)
            {
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x91: return "Scroll Lock";
                case 0x13: return "Pause";
                case 0x20: return "Space";
                case 0x09: return "Tab";
                case 0xC0: return "`";
            }

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    uint scan = MapVirtualKeyW((uint)vk, 0);
                    if (scan != 0)
                    {
                        var sb = new StringBuilder(64);
                        int lParam = (int)(scan << 16);
                        if (GetKeyNameTextW(lParam, sb, sb.Capacity) > 0)
                            return sb.ToString();
                    }
                }
                catch { }
            }

            return $"VK 0x{vk:X2}";
        }

        private static bool TryParseInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public sealed record LocFixInstallStatus(
        bool HasHookDll,
        bool HasConfigIni,
        bool HasLocPatch,
        bool HasRawPatch,
        bool HasCustomFonts,
        bool HasEnPack,
        bool HasRuPack,
        Version InstalledVersion);
}
