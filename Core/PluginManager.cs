using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EDAccountSwitcher.Core
{
    public enum PluginOptionType : uint
    {
        Bool = 0,
        Choice = 1,
        Action = 2,
        Text = 3
    }

    public sealed record PluginOptionInfo(
        int Index,
        PluginOptionType Type,
        string LabelRu,
        string LabelEn,
        bool BoolValue,
        string ValueRu,
        string ValueEn,
        bool Dimmed);

    public sealed class DiscoveredPlugin
    {
        public string Id { get; init; } = string.Empty;
        public string NameRu { get; init; } = string.Empty;
        public string NameEn { get; init; } = string.Empty;
        public string DescRu { get; init; } = string.Empty;
        public string DescEn { get; init; } = string.Empty;
        public string Version { get; init; } = "?";
        public bool DefaultEnabled { get; init; } = true;
        public bool IsEnabled { get; set; } = true;
        public int HooksTotal { get; init; }
        public string DllPath { get; set; } = string.Empty;
        public string RelativePath { get; set; } = string.Empty;
        public string PluginDirectory { get; set; } = string.Empty;
        public string IniPath { get; set; } = string.Empty;
        public string LogPath { get; set; } = string.Empty;
        public string PrevLogPath { get; set; } = string.Empty;
        public int? HotkeyVk { get; set; }
        public string TargetGameVersion { get; init; }
        public string GameExeVersion { get; init; }
        public bool HasGameVersionMismatch =>
            !string.IsNullOrWhiteSpace(TargetGameVersion) &&
            !string.IsNullOrWhiteSpace(GameExeVersion) &&
            !string.Equals(TargetGameVersion.Trim(), GameExeVersion.Trim(), StringComparison.OrdinalIgnoreCase);
        public bool HasIniFile => !string.IsNullOrEmpty(IniPath) && File.Exists(IniPath);
        public bool HasLogFile => !string.IsNullOrEmpty(LogPath) && File.Exists(LogPath);
        public bool IsIsolatedFolder { get; set; }
        public bool IsDisabledFolder =>
            IsIsolatedFolder &&
            !string.IsNullOrEmpty(PluginDirectory) &&
            Path.GetFileName(PluginDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                .EndsWith(PluginManager.DisabledSuffix, StringComparison.OrdinalIgnoreCase);
    }

    public sealed record PluginProbeInfo(
        string Id,
        string NameRu,
        string NameEn,
        string Version,
        bool DefaultEnabled,
        int HooksTotal,
        string TargetGameVersion = null,
        string DescRu = null,
        string DescEn = null);

    /// <summary>
    /// Discovers, inspects (C-ABI v2), enables/disables, installs, and uninstalls
    /// ED RU FIX plugins inside &lt;productDir&gt;\plugins\ matching ed_plugin_loader.h rules.
    /// </summary>
    public static class PluginManager
    {
        public const uint ExpectedApiVersion = 2;
        public const string PluginsFolderName = "plugins";
        public const string DisabledSuffix = ".disabled";

        [StructLayout(LayoutKind.Sequential)]
        private struct EdPluginInfoNative
        {
            public uint ApiVersion;
            public IntPtr Id;
            public IntPtr NameRu;
            public IntPtr NameEn;
            public IntPtr Version;
            [MarshalAs(UnmanagedType.I1)]
            public bool DefaultEnabled;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool QueryInfoDelegate(out EdPluginInfoNative info);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetHooksTotalDelegate();

        [StructLayout(LayoutKind.Sequential)]
        private struct EdPluginDescriptionNative
        {
            public IntPtr DescRu;
            public IntPtr DescEn;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EdPluginOptionNative
        {
            public uint Type;
            public IntPtr LabelRu;
            public IntPtr LabelEn;
            [MarshalAs(UnmanagedType.I1)]
            public bool BoolValue;
            public IntPtr ValueRu;
            public IntPtr ValueEn;
            [MarshalAs(UnmanagedType.I1)]
            public bool Dimmed;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool GetDescriptionDelegate(out EdPluginDescriptionNative desc);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetOptionCountDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool GetOptionDelegate(int idx, out EdPluginOptionNative opt);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void StepOptionDelegate(int idx, int dir);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool SetOptionTextDelegate(int idx, [MarshalAs(UnmanagedType.LPWStr)] string value);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetTargetGameVersionDelegate();

        private static readonly Regex EdVersionInProductRegex =
            new(@"\(ED\s+([0-9]+(?:\.[0-9]+)+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Resolves the Elite Dangerous display version (e.g. "4.4.2.1"), matching DINPUT8.dll's
        /// PluginHost_GetGameVersion(): prefers ED_FIX_GAME_VER from DINPUT8.dll ProductVersion
        /// ("1.2.0 (ED 4.4.2.1)"), falling back to VersionInfo.txt ("Version").
        /// Never uses EliteDangerous64.exe RT_VERSION (which is Cobra's internal build e.g. 334.925.0.0).
        /// </summary>
        public static string ReadGameExeVersion(string productDir)
        {
            if (string.IsNullOrWhiteSpace(productDir))
                return null;

            string dinputPath = Path.Combine(productDir, LocFixConfig.HookDllFileName);
            if (File.Exists(dinputPath))
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(dinputPath);
                    string raw = info.ProductVersion ?? info.FileVersion ?? string.Empty;
                    var m = EdVersionInProductRegex.Match(raw);
                    if (m.Success)
                        return m.Groups[1].Value;
                }
                catch { }
            }

            string versionInfoPath = Path.Combine(productDir, "VersionInfo.txt");
            if (File.Exists(versionInfoPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(versionInfoPath));
                    if (doc.RootElement.TryGetProperty("Version", out var vEl))
                    {
                        string v = vEl.ToString()?.Trim();
                        if (!string.IsNullOrEmpty(v))
                            return v;
                    }
                }
                catch { }
            }

            return null;
        }

        public static string GetPluginsDirectory(string productDir) =>
            string.IsNullOrWhiteSpace(productDir)
                ? string.Empty
                : Path.Combine(productDir, PluginsFolderName);

        /// <summary>
        /// Probes a single x64 DLL for C-ABI v2 exports and calls EdPlugin_QueryInfo (never EdPlugin_Init).
        /// Returns null if the file is not a valid ED RU FIX v2 plugin.
        /// </summary>
        public static PluginProbeInfo ProbeDll(string dllPath)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return null;

            IntPtr handle = IntPtr.Zero;
            try
            {
                if (!NativeLibrary.TryLoad(dllPath, out handle) || handle == IntPtr.Zero)
                    return null;

                if (!NativeLibrary.TryGetExport(handle, "EdPlugin_QueryInfo", out IntPtr queryPtr) ||
                    !NativeLibrary.TryGetExport(handle, "EdPlugin_Init", out _) ||
                    !NativeLibrary.TryGetExport(handle, "EdPlugin_Shutdown", out _) ||
                    !NativeLibrary.TryGetExport(handle, "EdPlugin_SetEnabled", out _))
                {
                    return null;
                }

                var queryFn = Marshal.GetDelegateForFunctionPointer<QueryInfoDelegate>(queryPtr);
                if (!queryFn(out var nativeInfo) || nativeInfo.ApiVersion != ExpectedApiVersion)
                    return null;

                string id = Marshal.PtrToStringUTF8(nativeInfo.Id)?.Trim();
                if (string.IsNullOrEmpty(id))
                    return null;

                string nameRu = Marshal.PtrToStringUni(nativeInfo.NameRu);
                string nameEn = Marshal.PtrToStringUni(nativeInfo.NameEn);
                string version = Marshal.PtrToStringUTF8(nativeInfo.Version);

                if (string.IsNullOrWhiteSpace(nameRu)) nameRu = id;
                if (string.IsNullOrWhiteSpace(nameEn)) nameEn = nameRu;
                if (string.IsNullOrWhiteSpace(version)) version = "?";

                int hooksTotal = 0;
                if (NativeLibrary.TryGetExport(handle, "EdPlugin_GetHooksTotal", out IntPtr hooksPtr))
                {
                    var hooksFn = Marshal.GetDelegateForFunctionPointer<GetHooksTotalDelegate>(hooksPtr);
                    try { hooksTotal = Math.Max(0, hooksFn()); } catch { }
                }

                string targetGameVersion = null;
                if (NativeLibrary.TryGetExport(handle, "EdPlugin_GetTargetGameVersion", out IntPtr verPtr))
                {
                    var verFn = Marshal.GetDelegateForFunctionPointer<GetTargetGameVersionDelegate>(verPtr);
                    try
                    {
                        IntPtr strPtr = verFn();
                        if (strPtr != IntPtr.Zero)
                        {
                            string s = Marshal.PtrToStringUTF8(strPtr)?.Trim();
                            if (!string.IsNullOrEmpty(s))
                                targetGameVersion = s;
                        }
                    }
                    catch { }
                }

                string descRu = null;
                string descEn = null;
                if (NativeLibrary.TryGetExport(handle, "EdPlugin_GetDescription", out IntPtr descPtr))
                {
                    var descFn = Marshal.GetDelegateForFunctionPointer<GetDescriptionDelegate>(descPtr);
                    try
                    {
                        if (descFn(out var nativeDesc))
                        {
                            descRu = Marshal.PtrToStringUni(nativeDesc.DescRu)?.Trim();
                            descEn = Marshal.PtrToStringUni(nativeDesc.DescEn)?.Trim();
                            if (string.IsNullOrEmpty(descEn)) descEn = descRu;
                            if (string.IsNullOrEmpty(descRu)) descRu = descEn;
                        }
                    }
                    catch { }
                }

                return new PluginProbeInfo(
                    Id: id,
                    NameRu: nameRu,
                    NameEn: nameEn,
                    Version: version,
                    DefaultEnabled: nativeInfo.DefaultEnabled,
                    HooksTotal: hooksTotal,
                    TargetGameVersion: targetGameVersion,
                    DescRu: descRu,
                    DescEn: descEn);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(handle); } catch { }
                }
            }
        }

        /// <summary>
        /// Collects candidate DLLs in exact ed_plugin_loader.h order:
        /// 1. plugins\&lt;subfolder&gt;\*.dll (alphabetical by folder, then filename)
        /// 2. plugins\*.dll (alphabetical by filename)
        /// </summary>
        public static IReadOnlyList<(string FullPath, string RelativePath, bool IsIsolated)> CollectCandidateDlls(string productDir)
        {
            var result = new List<(string, string, bool)>();
            string pluginsDir = GetPluginsDirectory(productDir);
            if (string.IsNullOrWhiteSpace(pluginsDir) || !Directory.Exists(pluginsDir))
                return result;

            try
            {
                // Active folders first, then .disabled folders (so active takes precedence on duplicate IDs)
                var subDirs = Directory.GetDirectories(pluginsDir)
                    .OrderBy(d => Path.GetFileName(d).EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);

                foreach (string subDir in subDirs)
                {
                    string folderName = Path.GetFileName(subDir);
                    var dlls = Directory.GetFiles(subDir, "*.dll", SearchOption.TopDirectoryOnly)
                        .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

                    foreach (string dll in dlls)
                    {
                        string rel = Path.Combine(PluginsFolderName, folderName, Path.GetFileName(dll));
                        result.Add((dll, rel, true));
                    }
                }

                var directDlls = Directory.GetFiles(pluginsDir, "*.dll", SearchOption.TopDirectoryOnly)
                    .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

                foreach (string dll in directDlls)
                {
                    string rel = Path.Combine(PluginsFolderName, Path.GetFileName(dll));
                    result.Add((dll, rel, false));
                }
            }
            catch { }

            return result;
        }

        public static IReadOnlyList<DiscoveredPlugin> DiscoverPlugins(string productDir, LocFixConfig config = null)
        {
            config ??= LocFixConfig.LoadFromDirectory(productDir);
            string gameExeVersion = ReadGameExeVersion(productDir);
            var candidates = CollectCandidateDlls(productDir);
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var plugins = new List<DiscoveredPlugin>();

            foreach (var (fullPath, relPath, isIsolated) in candidates)
            {
                var probe = ProbeDll(fullPath);
                if (probe == null)
                    continue;

                if (!seenIds.Add(probe.Id))
                    continue;

                string pluginDir = Path.GetDirectoryName(fullPath) ?? GetPluginsDirectory(productDir);
                string iniPath = Path.Combine(pluginDir, $"ed_{probe.Id}.ini");
                string logPath = Path.Combine(pluginDir, $"ed_{probe.Id}.log");
                string prevLogPath = Path.Combine(pluginDir, $"ed_{probe.Id}.prev.log");
                string folderName = Path.GetFileName(pluginDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                bool isDisabledFolder = isIsolated && folderName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);

                plugins.Add(new DiscoveredPlugin
                {
                    Id = probe.Id,
                    NameRu = probe.NameRu,
                    NameEn = probe.NameEn,
                    DescRu = probe.DescRu ?? string.Empty,
                    DescEn = probe.DescEn ?? string.Empty,
                    Version = probe.Version,
                    DefaultEnabled = probe.DefaultEnabled,
                    IsEnabled = !isDisabledFolder && config.GetPluginEnabled(probe.Id, probe.DefaultEnabled),
                    HooksTotal = probe.HooksTotal,
                    DllPath = fullPath,
                    RelativePath = relPath,
                    PluginDirectory = pluginDir,
                    IniPath = iniPath,
                    LogPath = logPath,
                    PrevLogPath = prevLogPath,
                    HotkeyVk = config.GetPluginHotkey(probe.Id),
                    TargetGameVersion = probe.TargetGameVersion,
                    GameExeVersion = gameExeVersion,
                    IsIsolatedFolder = isIsolated
                });
            }

            return plugins.OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Installs a plugin from a .dll or .zip file into &lt;productDir&gt;\plugins\&lt;id&gt;\.
        /// Validates C-ABI v2 before copying and preserves existing ed_&lt;id&gt;.ini on update.
        /// </summary>
        public static PluginProbeInfo InstallFromFile(string productDir, string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(productDir) || !Directory.Exists(productDir))
                throw new DirectoryNotFoundException("Target game product directory does not exist.");

            if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
                throw new FileNotFoundException("Plugin file not found.", sourceFilePath);

            string ext = Path.GetExtension(sourceFilePath);
            if (string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                var probe = ProbeDll(sourceFilePath)
                    ?? throw new InvalidDataException("The selected DLL is not a valid ED RU FIX C-ABI v2 plugin.");

                string destDir = Path.Combine(GetPluginsDirectory(productDir), probe.Id);
                Directory.CreateDirectory(destDir);
                string destDll = Path.Combine(destDir, Path.GetFileName(sourceFilePath));
                File.Copy(sourceFilePath, destDll, overwrite: true);
                return probe;
            }

            if (string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "EDSwitcherPlugin_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    ZipFile.ExtractToDirectory(sourceFilePath, tempDir);

                    PluginProbeInfo foundProbe = null;
                    string foundDllDir = null;

                    foreach (string dll in Directory.GetFiles(tempDir, "*.dll", SearchOption.AllDirectories))
                    {
                        var probe = ProbeDll(dll);
                        if (probe != null)
                        {
                            foundProbe = probe;
                            foundDllDir = Path.GetDirectoryName(dll);
                            break;
                        }
                    }

                    if (foundProbe == null || string.IsNullOrEmpty(foundDllDir))
                        throw new InvalidDataException("Archive does not contain a valid ED RU FIX C-ABI v2 plugin DLL.");

                    string destDir = Path.Combine(GetPluginsDirectory(productDir), foundProbe.Id);
                    Directory.CreateDirectory(destDir);

                    string userIni = Path.Combine(destDir, $"ed_{foundProbe.Id}.ini");
                    bool hasExistingIni = File.Exists(userIni);

                    foreach (string file in Directory.GetFiles(foundDllDir, "*", SearchOption.TopDirectoryOnly))
                    {
                        string fileName = Path.GetFileName(file);
                        if (hasExistingIni && fileName.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                            continue;

                        File.Copy(file, Path.Combine(destDir, fileName), overwrite: true);
                    }

                    return foundProbe;
                }
                finally
                {
                    try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                }
            }

            throw new NotSupportedException("Only .dll and .zip plugin files are supported.");
        }

        public static void UninstallPlugin(DiscoveredPlugin plugin)
        {
            if (plugin == null)
                return;

            if (plugin.IsIsolatedFolder && Directory.Exists(plugin.PluginDirectory))
            {
                // Delete whole folder only if no other plugin DLLs live in it
                string[] otherDlls = Directory.GetFiles(plugin.PluginDirectory, "*.dll", SearchOption.TopDirectoryOnly);
                if (otherDlls.Length <= 1)
                {
                    Directory.Delete(plugin.PluginDirectory, recursive: true);
                    return;
                }
            }

            if (File.Exists(plugin.DllPath))
                File.Delete(plugin.DllPath);

            if (!string.IsNullOrEmpty(plugin.IniPath) && File.Exists(plugin.IniPath))
                File.Delete(plugin.IniPath);

            if (!string.IsNullOrEmpty(plugin.LogPath) && File.Exists(plugin.LogPath))
                File.Delete(plugin.LogPath);

            if (!string.IsNullOrEmpty(plugin.PrevLogPath) && File.Exists(plugin.PrevLogPath))
                File.Delete(plugin.PrevLogPath);
        }

        /// <summary>
        /// Enables or disables a plugin by renaming its folder with/without the ".disabled" suffix
        /// (so DINPUT8.dll completely skips loading disabled plugins) and updating ed_loc_config.ini.
        /// </summary>
        public static bool SetPluginEnabled(string productDir, DiscoveredPlugin plugin, bool enabled, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(productDir) || plugin == null)
            {
                error = "Invalid plugin or game directory.";
                return false;
            }

            try
            {
                string pluginsRoot = GetPluginsDirectory(productDir);
                string dllFileName = Path.GetFileName(plugin.DllPath);
                string iniFileName = Path.GetFileName(plugin.IniPath);

                if (enabled)
                {
                    if (plugin.IsIsolatedFolder && plugin.IsDisabledFolder && Directory.Exists(plugin.PluginDirectory))
                    {
                        string trimmed = plugin.PluginDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string targetDir = trimmed.Substring(0, trimmed.Length - DisabledSuffix.Length);
                        if (Directory.Exists(targetDir))
                        {
                            error = $"Target folder already exists: {Path.GetFileName(targetDir)}";
                            return false;
                        }

                        Directory.Move(trimmed, targetDir);
                        UpdatePluginPaths(plugin, targetDir, dllFileName, iniFileName, isIsolated: true);
                    }
                }
                else
                {
                    if (plugin.IsIsolatedFolder && Directory.Exists(plugin.PluginDirectory))
                    {
                        if (!plugin.IsDisabledFolder)
                        {
                            string trimmed = plugin.PluginDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                            string targetDir = trimmed + DisabledSuffix;
                            if (Directory.Exists(targetDir))
                            {
                                error = $"Target folder already exists: {Path.GetFileName(targetDir)}";
                                return false;
                            }

                            Directory.Move(trimmed, targetDir);
                            UpdatePluginPaths(plugin, targetDir, dllFileName, iniFileName, isIsolated: true);
                        }
                    }
                    else if (!plugin.IsIsolatedFolder && File.Exists(plugin.DllPath))
                    {
                        // Move loose root DLL (and its sibling INI if present) into plugins\<id>.disabled\
                        string targetDir = Path.Combine(pluginsRoot, plugin.Id + DisabledSuffix);
                        Directory.CreateDirectory(targetDir);

                        string destDll = Path.Combine(targetDir, dllFileName);
                        File.Move(plugin.DllPath, destDll, overwrite: true);

                        if (!string.IsNullOrEmpty(plugin.IniPath) && File.Exists(plugin.IniPath))
                        {
                            string destIni = Path.Combine(targetDir, iniFileName);
                            File.Move(plugin.IniPath, destIni, overwrite: true);
                        }

                        UpdatePluginPaths(plugin, targetDir, dllFileName, iniFileName, isIsolated: true);
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            plugin.IsEnabled = enabled;

            var config = LocFixConfig.LoadFromDirectory(productDir);
            config.SetPluginEnabled(plugin.Id, enabled);
            return LocFixConfig.SaveToDirectory(productDir, config, out error);
        }

        private static void UpdatePluginPaths(
            DiscoveredPlugin plugin,
            string newPluginDir,
            string dllFileName,
            string iniFileName,
            bool isIsolated)
        {
            string folderName = Path.GetFileName(newPluginDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            plugin.PluginDirectory = newPluginDir;
            plugin.DllPath = Path.Combine(newPluginDir, dllFileName);
            plugin.IniPath = Path.Combine(newPluginDir, iniFileName);
            plugin.LogPath = Path.Combine(newPluginDir, $"ed_{plugin.Id}.log");
            plugin.PrevLogPath = Path.Combine(newPluginDir, $"ed_{plugin.Id}.prev.log");
            plugin.RelativePath = isIsolated
                ? Path.Combine(PluginsFolderName, folderName, dllFileName)
                : Path.Combine(PluginsFolderName, dllFileName);
            plugin.IsIsolatedFolder = isIsolated;
        }

        /// <summary>
        /// Reads offline C-ABI v2 options from a plugin DLL without calling EdPlugin_Init,
        /// and immediately unloads the DLL so it is never left locked on disk.
        /// </summary>
        public static IReadOnlyList<PluginOptionInfo> ReadPluginOptions(string dllPath)
        {
            var list = new List<PluginOptionInfo>();
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return list;

            IntPtr handle = IntPtr.Zero;
            try
            {
                if (!NativeLibrary.TryLoad(dllPath, out handle) || handle == IntPtr.Zero)
                    return list;

                if (!NativeLibrary.TryGetExport(handle, "EdPlugin_GetOptionCount", out IntPtr countPtr) ||
                    !NativeLibrary.TryGetExport(handle, "EdPlugin_GetOption", out IntPtr getPtr))
                {
                    return list;
                }

                var countFn = Marshal.GetDelegateForFunctionPointer<GetOptionCountDelegate>(countPtr);
                var getFn = Marshal.GetDelegateForFunctionPointer<GetOptionDelegate>(getPtr);

                int count = countFn();
                if (count <= 0 || count > 128)
                    return list;

                for (int i = 0; i < count; i++)
                {
                    if (!getFn(i, out var opt))
                        continue;

                    string labelRu = Marshal.PtrToStringUni(opt.LabelRu) ?? string.Empty;
                    string labelEn = Marshal.PtrToStringUni(opt.LabelEn);
                    if (string.IsNullOrEmpty(labelEn)) labelEn = labelRu;

                    string valueRu = Marshal.PtrToStringUni(opt.ValueRu) ?? string.Empty;
                    string valueEn = Marshal.PtrToStringUni(opt.ValueEn);
                    if (string.IsNullOrEmpty(valueEn)) valueEn = valueRu;

                    var optType = Enum.IsDefined(typeof(PluginOptionType), opt.Type)
                        ? (PluginOptionType)opt.Type
                        : PluginOptionType.Action;

                    list.Add(new PluginOptionInfo(
                        Index: i,
                        Type: optType,
                        LabelRu: labelRu,
                        LabelEn: labelEn,
                        BoolValue: opt.BoolValue,
                        ValueRu: valueRu,
                        ValueEn: valueEn,
                        Dimmed: opt.Dimmed));
                }
            }
            catch { }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(handle); } catch { }
                }
            }

            return list;
        }

        /// <summary>
        /// Invokes EdPlugin_StepOption(idx, dir) in offline mode (without EdPlugin_Init)
        /// and returns the refreshed options list before unloading the DLL.
        /// </summary>
        public static IReadOnlyList<PluginOptionInfo> StepPluginOption(string dllPath, int idx, int dir)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return Array.Empty<PluginOptionInfo>();

            IntPtr handle = IntPtr.Zero;
            try
            {
                if (!NativeLibrary.TryLoad(dllPath, out handle) || handle == IntPtr.Zero)
                    return Array.Empty<PluginOptionInfo>();

                if (NativeLibrary.TryGetExport(handle, "EdPlugin_StepOption", out IntPtr stepPtr))
                {
                    var stepFn = Marshal.GetDelegateForFunctionPointer<StepOptionDelegate>(stepPtr);
                    stepFn(idx, dir);
                }

                return ReadOptionsFromHandle(handle);
            }
            catch
            {
                return Array.Empty<PluginOptionInfo>();
            }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(handle); } catch { }
                }
            }
        }

        /// <summary>
        /// Invokes EdPlugin_SetOptionText(idx, value) in offline mode (without EdPlugin_Init)
        /// and returns the refreshed options list before unloading the DLL.
        /// </summary>
        public static IReadOnlyList<PluginOptionInfo> SetPluginOptionText(string dllPath, int idx, string value)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return Array.Empty<PluginOptionInfo>();

            IntPtr handle = IntPtr.Zero;
            try
            {
                if (!NativeLibrary.TryLoad(dllPath, out handle) || handle == IntPtr.Zero)
                    return Array.Empty<PluginOptionInfo>();

                if (NativeLibrary.TryGetExport(handle, "EdPlugin_SetOptionText", out IntPtr setPtr))
                {
                    var setFn = Marshal.GetDelegateForFunctionPointer<SetOptionTextDelegate>(setPtr);
                    setFn(idx, value ?? string.Empty);
                }

                return ReadOptionsFromHandle(handle);
            }
            catch
            {
                return Array.Empty<PluginOptionInfo>();
            }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(handle); } catch { }
                }
            }
        }

        private static IReadOnlyList<PluginOptionInfo> ReadOptionsFromHandle(IntPtr handle)
        {
            var list = new List<PluginOptionInfo>();
            if (!NativeLibrary.TryGetExport(handle, "EdPlugin_GetOptionCount", out IntPtr countPtr) ||
                !NativeLibrary.TryGetExport(handle, "EdPlugin_GetOption", out IntPtr getPtr))
            {
                return list;
            }

            var countFn = Marshal.GetDelegateForFunctionPointer<GetOptionCountDelegate>(countPtr);
            var getFn = Marshal.GetDelegateForFunctionPointer<GetOptionDelegate>(getPtr);

            int count = countFn();
            if (count <= 0 || count > 128)
                return list;

            for (int i = 0; i < count; i++)
            {
                if (!getFn(i, out var opt))
                    continue;

                string labelRu = Marshal.PtrToStringUni(opt.LabelRu) ?? string.Empty;
                string labelEn = Marshal.PtrToStringUni(opt.LabelEn);
                if (string.IsNullOrEmpty(labelEn)) labelEn = labelRu;

                string valueRu = Marshal.PtrToStringUni(opt.ValueRu) ?? string.Empty;
                string valueEn = Marshal.PtrToStringUni(opt.ValueEn);
                if (string.IsNullOrEmpty(valueEn)) valueEn = valueRu;

                var optType = Enum.IsDefined(typeof(PluginOptionType), opt.Type)
                    ? (PluginOptionType)opt.Type
                    : PluginOptionType.Action;

                list.Add(new PluginOptionInfo(
                    Index: i,
                    Type: optType,
                    LabelRu: labelRu,
                    LabelEn: labelEn,
                    BoolValue: opt.BoolValue,
                    ValueRu: valueRu,
                    ValueEn: valueEn,
                    Dimmed: opt.Dimmed));
            }

            return list;
        }

        public static string ReadPluginIni(DiscoveredPlugin plugin)
        {
            if (plugin == null || string.IsNullOrEmpty(plugin.IniPath) || !File.Exists(plugin.IniPath))
                return string.Empty;

            return File.ReadAllText(plugin.IniPath, Encoding.UTF8);
        }

        public static void WritePluginIni(DiscoveredPlugin plugin, string content)
        {
            if (plugin == null || string.IsNullOrEmpty(plugin.IniPath))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(plugin.IniPath)!);
            File.WriteAllText(plugin.IniPath, content ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
