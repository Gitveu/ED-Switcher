using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace EDAccountSwitcher.Core
{
    public class InstalledProduct
    {
        public string Name { get; set; }
        public string DirectoryName { get; set; }
        public Version Version { get; set; }
        public string Executable { get; set; }
        public string Filter { get; set; }

        public InstalledProduct(
            string name,
            string directoryName,
            Version version,
            string executable,
            string filter)
        {
            Name = name;
            DirectoryName = directoryName;
            Version = version;
            Executable = executable;
            Filter = filter;
        }
    }

    public static class GameLocator
    {
        public static bool IsValidInstallDir(string? path)
        {
            return !string.IsNullOrWhiteSpace(path)
                && File.Exists(
                    Path.Combine(path, "EDLaunch.exe"));
        }

        public static string? FindInstallDir(
            string? configuredGameLocation = null)
        {
            if (IsValidInstallDir(configuredGameLocation))
                return configuredGameLocation;

            foreach (var candidate in EnumerateInstallCandidates())
            {
                if (IsValidInstallDir(candidate))
                    return candidate;
            }

            return null;
        }

        public static IEnumerable<string> EnumerateInstallCandidates()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IEnumerable<string> YieldUnique(IEnumerable<string?> paths)
            {
                foreach (var p in paths)
                {
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    string normalized = p.Trim().TrimEnd('\\', '/');
                    if (normalized.Length > 0 && seen.Add(normalized))
                        yield return normalized;
                }
            }

            var raw = new List<string?>();

            // 1. Steam libraries (registry + libraryfolders.vdf across all drives)
            foreach (var steamLib in GetSteamLibraryFolders())
                raw.Add(Path.Combine(steamLib, "steamapps", "common", "Elite Dangerous"));

            // 2. Epic Games manifests
            foreach (var epicDir in GetEpicInstallLocations())
                raw.Add(epicDir);

            // 3. Windows Uninstall registry keys (Frontier Standalone / Steam / Epic)
            foreach (var uninstallDir in GetUninstallRegistryLocations())
                raw.Add(uninstallDir);

            // 4. Standard fallback folders
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            raw.Add(Path.Combine(programFilesX86, @"Steam\steamapps\common\Elite Dangerous"));
            raw.Add(Path.Combine(programFiles, @"Epic Games\EliteDangerous"));
            raw.Add(Path.Combine(programFilesX86, @"Frontier\EDLaunch"));
            raw.Add(Path.Combine(programFilesX86, "Frontier"));
            raw.Add(Path.Combine(localAppData, @"Frontier_Developments\EDLaunch"));
            raw.Add(Path.Combine(localAppData, "Frontier_Developments"));
            raw.Add(AppContext.BaseDirectory);

            return YieldUnique(raw);
        }

        public static IReadOnlyList<string> ParseSteamLibraryFoldersVdf(string vdfContent)
        {
            var folders = new List<string>();
            if (string.IsNullOrWhiteSpace(vdfContent))
                return folders;

            foreach (Match match in Regex.Matches(vdfContent, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
            {
                string path = match.Groups[1].Value.Replace("\\\\", "\\").Trim();
                if (!string.IsNullOrEmpty(path))
                    folders.Add(path);
            }

            return folders;
        }

        private static IEnumerable<string> GetSteamLibraryFolders()
        {
            var steamRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (OperatingSystem.IsWindows())
            {
                TryAddRegString(Registry.CurrentUser, @"SOFTWARE\Valve\Steam", "SteamPath", steamRoots);
                TryAddRegString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", steamRoots);
                TryAddRegString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath", steamRoots);
            }

            var libraries = new List<string>();
            foreach (var root in steamRoots)
            {
                string normalizedRoot = root.Replace('/', '\\');
                libraries.Add(normalizedRoot);

                string vdfPath = Path.Combine(normalizedRoot, "steamapps", "libraryfolders.vdf");
                try
                {
                    if (File.Exists(vdfPath))
                        libraries.AddRange(ParseSteamLibraryFoldersVdf(File.ReadAllText(vdfPath)));
                }
                catch { }
            }

            return libraries;
        }

        private static IEnumerable<string> GetEpicInstallLocations()
        {
            var results = new List<string>();
            try
            {
                string manifestsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "Epic", "EpicGamesLauncher", "Data", "Manifests");

                if (!Directory.Exists(manifestsDir))
                    return results;

                foreach (var file in Directory.EnumerateFiles(manifestsDir, "*.item"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(file));
                        var root = doc.RootElement;

                        string? displayName = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() : null;
                        string? installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;

                        if (!string.IsNullOrWhiteSpace(installLoc) &&
                            ((displayName?.Contains("Elite Dangerous", StringComparison.OrdinalIgnoreCase) == true) ||
                             IsValidInstallDir(installLoc)))
                        {
                            results.Add(installLoc);
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return results;
        }

        private static IEnumerable<string> GetUninstallRegistryLocations()
        {
            var results = new List<string>();
            if (!OperatingSystem.IsWindows())
                return results;

            var roots = new (RegistryKey Hive, string SubKey)[]
            {
                (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var (hive, subKeyPath) in roots)
            {
                try
                {
                    using var uninstallKey = hive.OpenSubKey(subKeyPath);
                    if (uninstallKey == null) continue;

                    foreach (var name in uninstallKey.GetSubKeyNames())
                    {
                        try
                        {
                            using var appKey = uninstallKey.OpenSubKey(name);
                            var displayName = appKey?.GetValue("DisplayName")?.ToString();
                            if (displayName == null || !displayName.Contains("Elite Dangerous", StringComparison.OrdinalIgnoreCase))
                                continue;

                            var loc = appKey?.GetValue("InstallLocation")?.ToString();
                            if (!string.IsNullOrWhiteSpace(loc))
                                results.Add(loc);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return results;
        }

        private static void TryAddRegString(RegistryKey hive, string subKey, string valueName, HashSet<string> target)
        {
            try
            {
                using var key = hive.OpenSubKey(subKey);
                var val = key?.GetValue(valueName)?.ToString();
                if (!string.IsNullOrWhiteSpace(val))
                    target.Add(val.Trim());
            }
            catch { }
        }

        public static string? FindMinEdLauncher(
            string? edInstallDir,
            string? configuredPath = null)
        {
            if (!string.IsNullOrWhiteSpace(configuredPath)
                && File.Exists(configuredPath))
            {
                return configuredPath;
            }

            if (IsValidInstallDir(edInstallDir))
            {
                var candidate = Path.Combine(
                    edInstallDir!,
                    "MinEdLauncher.exe");

                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        public static IReadOnlyList<InstalledProduct> EnumerateProducts(
            string edInstallDir)
        {
            var productsDir = Path.Combine(
                edInstallDir,
                "Products");

            if (!Directory.Exists(productsDir))
                return Array.Empty<InstalledProduct>();

            var products = new List<InstalledProduct>();

            InstalledProduct? odysseyProduct = null;

            foreach (var dir in Directory.EnumerateDirectories(productsDir))
            {
                var versionInfoPath = Path.Combine(
                    dir,
                    "VersionInfo.txt");

                if (!File.Exists(versionInfoPath))
                    continue;

                try
                {
                    using var document = JsonDocument.Parse(
                        File.ReadAllText(versionInfoPath));

                    var root = document.RootElement;

                    if (!root.TryGetProperty(
                            "Version",
                            out var versionElement))
                    {
                        continue;
                    }

                    if (!Version.TryParse(
                            versionElement.ToString(),
                            out var version))
                    {
                        continue;
                    }

                    if (!root.TryGetProperty(
                            "executable",
                            out var executableElement))
                    {
                        continue;
                    }

                    var directoryName =
                        Path.GetFileName(dir);

                    if (string.IsNullOrWhiteSpace(directoryName))
                        continue;

                    var rawName =
                        root.TryGetProperty(
                            "name",
                            out var nameElement)
                            ? nameElement.ToString()
                            : directoryName;

                    var displayName = GetDisplayName(
                        rawName,
                        directoryName,
                        version);

                    var filter = FilterFor(
                        directoryName,
                        version);

                    var product = new InstalledProduct(
                        displayName,
                        directoryName,
                        version,
                        executableElement.ToString(),
                        filter);

                    products.Add(product);

                    /*
                     * elite-dangerous-odyssey-64 — это Odyssey Live.
                     * Из него дополнительно создаётся Horizons Live
                     * с фильтром edh4.
                     */
                    if (string.Equals(
                            directoryName,
                            "elite-dangerous-odyssey-64",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        odysseyProduct = product;
                    }
                }
                catch (JsonException)
                {
                    // Некорректный VersionInfo.txt пропускаем.
                }
                catch (IOException)
                {
                    // Недоступный файл пропускаем.
                }
                catch (UnauthorizedAccessException)
                {
                    // Нет доступа к файлу — пропускаем.
                }
            }

            /*
             * Horizons Live использует каталог Odyssey,
             * но запускается с фильтром edh4.
             */
            if (odysseyProduct != null)
            {
                AddProductIfMissing(
                    products,
                    new InstalledProduct(
                        "Elite Dangerous: Horizons (Live)",
                        odysseyProduct.DirectoryName,
                        odysseyProduct.Version,
                        odysseyProduct.Executable,
                        "edh4"));
            }

            return products
                .GroupBy(
                    product =>
                        $"{product.DirectoryName}|{product.Filter}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(GetSortOrder)
                .ThenBy(
                    product => product.Name,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void AddProductIfMissing(
            List<InstalledProduct> products,
            InstalledProduct product)
        {
            bool alreadyExists = products.Any(existing =>
                string.Equals(
                    existing.DirectoryName,
                    product.DirectoryName,
                    StringComparison.OrdinalIgnoreCase)
                &&
                string.Equals(
                    existing.Filter,
                    product.Filter,
                    StringComparison.OrdinalIgnoreCase));

            if (!alreadyExists)
                products.Add(product);
        }

        private static string GetDisplayName(
            string rawName,
            string directoryName,
            Version version)
        {
            return directoryName.ToLowerInvariant() switch
            {
                /*
                 * Это именно Horizons Legacy,
                 * а не обычный Legacy и не Horizons Live.
                 */
                "elite-dangerous-64" =>
                    "Elite Dangerous: Horizons (Legacy)",

                "elite-dangerous-odyssey-64" =>
                    "Elite Dangerous: Odyssey (Live)",

                "elite-dangerous-pub-test" =>
                    "Elite Dangerous: Public Test",

                "multiplayer-arena-64" =>
                    "Elite Dangerous: Arena",

                "combat_tutorial_demo" =>
                    "Single Player Combat Training",

                /*
                 * version оставлен в сигнатуре,
                 * потому что он используется общей схемой
                 * чтения VersionInfo.txt.
                 */
                _ => rawName
            };
        }

        private static string FilterFor(
            string directoryName,
            Version version)
        {
            return directoryName.ToLowerInvariant() switch
            {
                /*
                 * Odyssey Live.
                 */
                "elite-dangerous-odyssey-64" =>
                    "edo",

                /*
                 * Horizons Legacy.
                 *
                 * MinEdLauncher получает:
                 * /edh
                 */
                "elite-dangerous-64" =>
                    "edh",

                /*
                 * Если в Products существует отдельный
                 * каталог обычного Legacy, оставляем для него /ed.
                 */
                "elite-dangerous-legacy-64" =>
                    "ed",

                "elite-dangerous-legacy" =>
                    "ed",

                /*
                 * Arena.
                 */
                "multiplayer-arena-64" =>
                    "eda",

                var other =>
                    other
            };
        }

        private static int GetSortOrder(
            InstalledProduct product)
        {
            return product.Filter.ToLowerInvariant() switch
            {
                "edo" => 0,
                "edh4" => 1,
                "edh" => 2,
                "ed" => 3,
                "eda" => 4,
                _ => 100
            };
        }
    }
}
