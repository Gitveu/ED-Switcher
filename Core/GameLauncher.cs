using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EDAccountSwitcher.Core
{
    public sealed record GameLaunchRequest(
        string EdInstallDir,
        string ProfileName,
        InstalledProduct Product,
        bool VrMode,
        string? GameLanguage);

    public sealed record GameLaunchResult(
        bool Success,
        int? ProcessId = null,
        string? ErrorMessage = null);

    /// <summary>
    /// Built-in Elite Dangerous launcher for Frontier accounts.
    /// Authenticates directly against Frontier API, resolves authorized product parameters,
    /// and launches EliteDangerous64.exe without external MinEdLauncher.exe.
    /// </summary>
    public static class GameLauncher
    {
        public static async Task<GameLaunchResult> LaunchAsync(
            GameLaunchRequest request,
            Action<string, bool>? log = null,
            CancellationToken ct = default)
        {
            void LogInfo(string msg) => log?.Invoke(msg, false);
            void LogErr(string msg) => log?.Invoke(msg, true);

            if (!GameLocator.IsValidInstallDir(request.EdInstallDir))
                return new GameLaunchResult(false, ErrorMessage: "Elite Dangerous install directory is not valid.");

            // 1. Read saved credentials from .frontier-<profile>.cred
            CredStore credStore;
            try
            {
                credStore = CredStore.FromEdInstallDir(request.EdInstallDir);
            }
            catch (Exception ex)
            {
                return new GameLaunchResult(false, ErrorMessage: ex.Message);
            }

            string credPath = credStore.CredPathForProfile(request.ProfileName);
            CredResult cred = credStore.ReadCredentials(credPath);
            if (cred.Status != CredStatus.Found || string.IsNullOrEmpty(cred.Username) || string.IsNullOrEmpty(cred.EncryptedPassword))
                return new GameLaunchResult(false, ErrorMessage: cred.Message ?? $"Credentials not found for '{request.ProfileName}'.");

            if (string.IsNullOrEmpty(cred.Token))
                return new GameLaunchResult(false, ErrorMessage: "Machine token is missing. Please re-add this account to complete 2FA.");

            string password;
            try
            {
                password = credStore.Decrypt(cred.EncryptedPassword);
            }
            catch (Exception ex)
            {
                return new GameLaunchResult(false, ErrorMessage: $"Failed to decrypt saved password: {ex.Message}");
            }

            // 2. Authenticate with Frontier API
            string profileTag = SettingsStore.GetString($"ProfileTag_{request.ProfileName.ToLowerInvariant()}", null);
            string machineId = !string.IsNullOrWhiteSpace(profileTag)
                ? profileTag.Trim()
                : MachineId.GetId();
            using var auth = new FrontierAuth(machineId);

            LogInfo($"Authenticating profile '{request.ProfileName}' with Frontier...");
            SignInResult signIn = await auth.SignInAsync(cred.Username, password, cred.Token, ct).ConfigureAwait(false);

            if (signIn is SignInResult.RequiresTwoFactor)
            {
                return new GameLaunchResult(false, ErrorMessage: "Two-factor verification is required again. Please re-add this account in Add Account.");
            }
            if (signIn is SignInResult.Error signInErr)
            {
                return new GameLaunchResult(false, ErrorMessage: $"Frontier authentication failed: {signInErr.Message}");
            }

            var success = (SignInResult.Success)signIn;
            string authToken = success.AuthToken;
            string machineToken = success.MachineToken ?? cred.Token;

            if (!string.IsNullOrWhiteSpace(success.RegisteredName))
                LogInfo($"Authenticated as {success.RegisteredName}.");
            else
                LogInfo("Authenticated successfully.");

            // 3. Fetch authorized products to get ServerArgs / GameArgs / TestApi
            LogInfo("Fetching authorized products...");
            IReadOnlyList<AuthorizedProductInfo> authorizedProducts;
            try
            {
                authorizedProducts = await auth.GetAuthorizedProductsAsync(authToken, machineToken, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new GameLaunchResult(false, ErrorMessage: ex.Message);
            }

            string productsDir = Path.Combine(request.EdInstallDir, "Products");
            AuthorizedProductInfo? matchedProduct = MatchAuthorizedProduct(authorizedProducts, request.Product, productsDir);

            if (matchedProduct == null)
            {
                LogErr($"Product '{request.Product.Name}' ({request.Product.Filter}) was not found in authorized purchases; attempting direct launch.");
            }
            else
            {
                LogInfo($"Authorized product matched: {matchedProduct.Name} ({matchedProduct.Sku}).");
            }

            // 4. Locate product executable and read offline flag from VersionInfo.txt
            string productDir = ResolveProductDirectory(productsDir, request.Product, matchedProduct);
            string exePath = Path.Combine(productDir, request.Product.Executable);
            if (!File.Exists(exePath))
                return new GameLaunchResult(false, ErrorMessage: $"Game executable not found: {exePath}");

            bool isOffline = ReadIsOffline(productDir);
            string? resolvedGameLang = ResolveGameLanguageArg(request.EdInstallDir, request.GameLanguage);

            // 5. Build launch arguments (exact match to Frontier / min-ed-launcher protocol)
            string args = BuildLaunchArguments(
                authToken: authToken,
                machineToken: machineToken,
                isOnline: !isOffline,
                vrMode: request.VrMode,
                gameLanguage: resolvedGameLang,
                product: matchedProduct);

            string safeOptions = BuildTargetOptions(request.VrMode, resolvedGameLang, matchedProduct);
            LogInfo($"Launching {Path.GetFileName(exePath)} ({request.Product.Name}) [{safeOptions}]...");

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? productDir,
                    UseShellExecute = false,
                    CreateNoWindow = false
                };

                if (!string.IsNullOrWhiteSpace(profileTag))
                {
                    startInfo.Environment[MachineId.GetProfileEnvKey()] = machineId;
                }

                var process = Process.Start(startInfo);
                if (process == null)
                    return new GameLaunchResult(false, ErrorMessage: "Failed to start game process.");

                LogInfo($"Game started (PID: {process.Id}).");
                return new GameLaunchResult(true, ProcessId: process.Id);
            }
            catch (Exception ex)
            {
                return new GameLaunchResult(false, ErrorMessage: $"Failed to start game: {ex.Message}");
            }
        }

        public static string BuildLaunchArguments(
            string authToken,
            string machineToken,
            bool isOnline,
            bool vrMode,
            string? gameLanguage,
            AuthorizedProductInfo? product)
        {
            var serverArgsParts = new List<string>();
            if (product != null)
            {
                if (product.TestApi)
                    serverArgsParts.Add("/Test");
                if (!string.IsNullOrWhiteSpace(product.ServerArgs))
                    serverArgsParts.Add(product.ServerArgs.Trim());
            }

            string serverArgs = string.Join(" ", serverArgsParts);
            string serverToken = isOnline
                ? (string.IsNullOrEmpty(serverArgs)
                    ? $"ServerToken {machineToken} {authToken}"
                    : $"ServerToken {machineToken} {authToken} {serverArgs}")
                : string.Empty;

            string targetOptions = BuildTargetOptions(vrMode, gameLanguage, product);
            return $"\"{serverToken}\" {targetOptions}";
        }

        private static string BuildTargetOptions(bool vrMode, string? gameLanguage, AuthorizedProductInfo? product)
        {
            var targetOptions = new List<string>();
            if (!string.IsNullOrWhiteSpace(gameLanguage))
                targetOptions.Add($"/language {gameLanguage.Trim()}");

            targetOptions.Add(vrMode ? "/vr" : "/novr");

            if (product != null && !string.IsNullOrWhiteSpace(product.GameArgs))
                targetOptions.Add(product.GameArgs.Trim());

            return string.Join(" ", targetOptions);
        }

        /// <summary>
        /// Maps a two-letter language code (e.g. "ru", "en") to Elite Dangerous's internal
        /// /language argument using LocalResources.dll from the game install directory
        /// (same mechanism as Cobra.getGameLang in min-ed-launcher).
        /// </summary>
        public static string? ResolveGameLanguageArg(string edInstallDir, string? langCode)
        {
            try
            {
                string dllPath = Path.Combine(edInstallDir, "LocalResources.dll");
                if (!File.Exists(dllPath))
                    return null;

                var asm = Assembly.LoadFrom(dllPath);
                var resManager = new ResourceManager("LocalResources.Properties.Resources", asm);

                if (!string.IsNullOrWhiteSpace(langCode))
                {
                    string normalized = langCode.Trim().ToLowerInvariant();
                    if (Directory.Exists(Path.Combine(edInstallDir, normalized)) ||
                        normalized.Equals("en", StringComparison.OrdinalIgnoreCase))
                    {
                        var culture = CultureInfo.CreateSpecificCulture(normalized);
                        return resManager.GetString("GameLanguage", culture);
                    }
                }

                string systemTwoLetter = GetOsUiLanguageTwoLetter();
                var systemCulture = CultureInfo.GetCultureInfo(systemTwoLetter);
                return resManager.GetString("GameLanguage", systemCulture);
            }
            catch
            {
                return null;
            }
        }

        private const uint MuiLanguageName = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetUserPreferredUILanguages(
            uint dwFlags,
            out uint pulNumLanguages,
            char[]? pwszLanguagesBuffer,
            ref uint pcchLanguagesBuffer);

        /// <summary>
        /// Returns the real OS UI language (e.g. "en", "ru") without being affected by
        /// LocalizationManager overriding CultureInfo.CurrentUICulture for the switcher UI.
        /// </summary>
        public static string GetOsUiLanguageTwoLetter()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    uint bufferSize = 0;
                    if (GetUserPreferredUILanguages(MuiLanguageName, out _, null, ref bufferSize) && bufferSize > 0)
                    {
                        var buffer = new char[bufferSize];
                        if (GetUserPreferredUILanguages(MuiLanguageName, out _, buffer, ref bufferSize))
                        {
                            var first = new string(buffer, 0, (int)bufferSize)
                                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                                .FirstOrDefault();

                            if (!string.IsNullOrWhiteSpace(first))
                                return first.Split('-')[0].ToLowerInvariant();
                        }
                    }
                }
            }
            catch { }

            return CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        }

        public static AuthorizedProductInfo? MatchAuthorizedProduct(
            IReadOnlyList<AuthorizedProductInfo> authorizedProducts,
            InstalledProduct installed,
            string productsDir)
        {
            if (authorizedProducts == null || authorizedProducts.Count == 0)
                return null;

            // 1. SKU filter overrides (Frontier sometimes sends mismatched filters for Odyssey/Horizons Live)
            if (string.Equals(installed.Filter, "edo", StringComparison.OrdinalIgnoreCase))
            {
                var odysseyBySku = authorizedProducts.FirstOrDefault(p =>
                    string.Equals(p.Sku, "FORC-FDEV-DO-1000", StringComparison.OrdinalIgnoreCase));
                if (odysseyBySku != null)
                    return odysseyBySku;
            }
            else if (string.Equals(installed.Filter, "edh4", StringComparison.OrdinalIgnoreCase))
            {
                var horizonsBySku = authorizedProducts.FirstOrDefault(p =>
                    string.Equals(p.Sku, "FORC-FDEV-DO-38-IN-40", StringComparison.OrdinalIgnoreCase));
                if (horizonsBySku != null)
                    return horizonsBySku;
            }

            // 2. Exact filter match (e.g., "edo", "edh4", "edh", "ed", "eda")
            if (!string.IsNullOrWhiteSpace(installed.Filter))
            {
                var byFilter = authorizedProducts.FirstOrDefault(p =>
                    p.Filter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(f => string.Equals(f, installed.Filter, StringComparison.OrdinalIgnoreCase)));

                if (byFilter != null)
                    return byFilter;
            }

            // 2. Match by SKU overrides for Odyssey / Horizons Live when Frontier sends mismatched filters
            if (string.Equals(installed.Filter, "edo", StringComparison.OrdinalIgnoreCase))
            {
                var odyssey = authorizedProducts.FirstOrDefault(p =>
                    string.Equals(p.Sku, "FORC-FDEV-DO-1000", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains("Odyssey", StringComparison.OrdinalIgnoreCase));
                if (odyssey != null)
                    return odyssey;
            }
            else if (string.Equals(installed.Filter, "edh4", StringComparison.OrdinalIgnoreCase))
            {
                var horizonsLive = authorizedProducts.FirstOrDefault(p =>
                    string.Equals(p.DirectoryName, installed.DirectoryName, StringComparison.OrdinalIgnoreCase) &&
                    p.Name.Contains("Horizons", StringComparison.OrdinalIgnoreCase));
                if (horizonsLive != null)
                    return horizonsLive;
            }

            // 3. Fallback: match by directory name (either DirectoryName or Sku)
            return authorizedProducts.FirstOrDefault(p =>
                string.Equals(p.DirectoryName, installed.DirectoryName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Sku, installed.DirectoryName, StringComparison.OrdinalIgnoreCase));
        }

        private static string ResolveProductDirectory(
            string productsDir,
            InstalledProduct installed,
            AuthorizedProductInfo? authorized)
        {
            string installedPath = Path.Combine(productsDir, installed.DirectoryName);
            if (Directory.Exists(installedPath))
                return installedPath;

            if (authorized != null)
            {
                string skuPath = Path.Combine(productsDir, authorized.Sku);
                if (Directory.Exists(skuPath))
                    return skuPath;

                string dirPath = Path.Combine(productsDir, authorized.DirectoryName);
                if (Directory.Exists(dirPath))
                    return dirPath;
            }

            return installedPath;
        }

        private static bool ReadIsOffline(string productDir)
        {
            try
            {
                string versionInfoPath = Path.Combine(productDir, "VersionInfo.txt");
                if (!File.Exists(versionInfoPath))
                    return false;

                using var doc = JsonDocument.Parse(File.ReadAllText(versionInfoPath));
                return doc.RootElement.TryGetProperty("offline", out var offline)
                    && offline.ValueKind == JsonValueKind.True;
            }
            catch
            {
                return false;
            }
        }
    }
}
