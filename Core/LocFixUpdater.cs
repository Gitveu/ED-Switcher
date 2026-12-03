using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EDAccountSwitcher.Core
{
    public sealed class LocFixReleaseInfo
    {
        public Version Version { get; init; }
        public string Tag { get; init; }
        public string Url { get; init; }
        public string AssetName { get; init; }
        public long Size { get; init; }
        public string Sha256 { get; init; }
    }

    /// <summary>
    /// Checks and installs/updates ED Localization Fix releases from
    /// https://github.com/Gitveu/ed-localization-fix into the selected game product folder
    /// while preserving user's ed_loc_config.ini.
    /// </summary>
    public static class LocFixUpdater
    {
        private const string Owner = "Gitveu";
        private const string Repo = "ed-localization-fix";

        private static readonly HttpClient Http = BuildClient();

        private static HttpClient BuildClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Switcher-LocFixUpdater");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static async Task<LocFixReleaseInfo> CheckLatestAsync(CancellationToken ct = default)
        {
            using var response = await Http.GetAsync(
                $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest", ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            if ((int)response.StatusCode == 403)
                throw new IOException("GitHub API rate limit exceeded");

            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagNode) ? tagNode.GetString() : null;
            if (!TryParseVersion(tag, out var version))
                return null;

            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;

            JsonElement? zipAsset = null;
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipAsset = asset;
                    break;
                }
            }

            if (zipAsset == null)
                return null;

            string sha = null;
            if (zipAsset.Value.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String)
            {
                string val = digest.GetString();
                if (val != null && val.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    sha = val.Substring(7);
            }

            return new LocFixReleaseInfo
            {
                Version = version,
                Tag = tag,
                Url = zipAsset.Value.GetProperty("browser_download_url").GetString(),
                AssetName = zipAsset.Value.GetProperty("name").GetString(),
                Size = zipAsset.Value.GetProperty("size").GetInt64(),
                Sha256 = sha
            };
        }

        public static async Task InstallAsync(
            LocFixReleaseInfo release,
            string targetProductDir,
            IProgress<double> progress = null,
            CancellationToken ct = default)
        {
            if (release == null)
                throw new ArgumentNullException(nameof(release));

            if (string.IsNullOrWhiteSpace(targetProductDir) || !Directory.Exists(targetProductDir))
                throw new DirectoryNotFoundException("Target game product directory does not exist.");

            string tempRoot = Path.Combine(Path.GetTempPath(), "EDSwitcherLocFix_" + Guid.NewGuid().ToString("N"));
            string archivePath = Path.Combine(tempRoot, release.AssetName);
            string extractDir = Path.Combine(tempRoot, "extracted");

            Directory.CreateDirectory(extractDir);

            try
            {
                using (var response = await Http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long total = response.Content.Headers.ContentLength ?? release.Size;

                    await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var target = File.Create(archivePath);

                    var buffer = new byte[81920];
                    long received = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        received += read;
                        progress?.Report(total > 0 ? (double)received / total : 0);
                    }
                }

                if (!string.IsNullOrEmpty(release.Sha256))
                {
                    using var sha = SHA256.Create();
                    await using var stream = File.OpenRead(archivePath);
                    string actual = Convert.ToHexString(await sha.ComputeHashAsync(stream, ct).ConfigureAwait(false));
                    if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("SHA-256 mismatch: " + actual);
                }

                ZipFile.ExtractToDirectory(archivePath, extractDir);

                // If the zip has a single nested folder, descend into it
                string sourceRoot = extractDir;
                var entries = Directory.GetFileSystemEntries(extractDir);
                if (entries.Length == 1 && Directory.Exists(entries[0]) && Directory.GetFiles(extractDir).Length == 0)
                    sourceRoot = entries[0];

                bool installedDinput = false;

                foreach (string srcFile in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
                {
                    string relPath = Path.GetRelativePath(sourceRoot, srcFile);
                    string fileName = Path.GetFileName(srcFile);

                    // Skip documentation/readme files from release archive if any
                    if (fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                        fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string dstFile = Path.Combine(targetProductDir, relPath);

                    // Never overwrite user's existing .ini files (ed_loc_config.ini or plugin ed_<id>.ini)
                    if (fileName.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && File.Exists(dstFile))
                        continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                    File.Copy(srcFile, dstFile, overwrite: true);

                    if (string.Equals(fileName, LocFixConfig.HookDllFileName, StringComparison.OrdinalIgnoreCase))
                        installedDinput = true;
                }

                // Clean up legacy v1.0.0 XINPUT9_1_0.dll ONLY if it belongs to ED RU FIX (never touch EDBF/EDUP's DLL)
                if (installedDinput)
                {
                    string legacyPath = Path.Combine(targetProductDir, LocFixConfig.LegacyHookDllFileName);
                    if (LocFixConfig.IsOurProxyDll(legacyPath))
                    {
                        try { File.Delete(legacyPath); } catch { }
                    }
                }
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        public static bool TryParseVersion(string tag, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(tag)) return false;

            string clean = tag.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash > 0) clean = clean.Substring(0, dash);

            string[] parts = clean.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return false;

            string normalized = string.Join(".", parts.Concat(Enumerable.Repeat("0", Math.Max(0, 3 - parts.Length))));
            return Version.TryParse(normalized, out version);
        }
    }
}
