using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;

using EDAccountSwitcher.Core;

using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class OverviewPage : UserControl
    {
        private const string AccountOrderSetting = "AccountOrder";

        public ObservableCollection<Account> Accounts { get; }
            = new ObservableCollection<Account>();

        public ObservableCollection<InstalledProduct> Products { get; }
            = new ObservableCollection<InstalledProduct>();

        /// <summary>
        /// Не сохраняем выбранный продукт во время первоначальной загрузки.
        /// </summary>
        private bool _isLoadingData;
        private CancellationTokenSource _locFixLogCts;

        public OverviewPage()
        {
            InitializeComponent();
            Unloaded += (_, _) => StopLocFixLogTail();

            ApplyToolTips();

            AccountsListView.ItemsSource = Accounts;
            ProductComboBox.ItemsSource = Products;

            LoadData();

            ProductComboBox.SelectionChanged += ProductComboBox_SelectionChanged;

            AppendLog(L.Get("Log_SystemInitialized"));

            _ = RefreshServerStatusAsync();
        }

        private void ApplyToolTips()
        {
            ToolTip.SetTip(CopyConsoleButton, L.Get("Overview_CopyToClipboard"));
            ToolTip.SetTip(SaveConsoleButton, L.Get("Overview_SaveToFile"));
            ToolTip.SetTip(ClearConsoleButton, L.Get("Overview_ClearConsole"));
            ToolTip.SetTip(ServerStatusButton, L.Get("ServerStatus_Tooltip"));
            ToolTip.SetTip(OpenProductDirButton, L.Get("Overview_OpenProductDir"));
        }

        private void OpenProductDirButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            string edPath = GetSetting("EdInstallPath")?.ToString();
            if (string.IsNullOrWhiteSpace(edPath) || !Directory.Exists(edPath))
            {
                AppendLog(L.Get("Log_InstallPathNotSet"), true);
                return;
            }

            string targetDir = edPath;
            if (ProductComboBox.SelectedItem is InstalledProduct product &&
                !string.IsNullOrWhiteSpace(product.DirectoryName))
            {
                string productDir = Path.Combine(edPath, "Products", product.DirectoryName);
                if (Directory.Exists(productDir))
                    targetDir = productDir;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = targetDir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                AppendLog(L.Format("Log_OpenDirFailed", ex.Message), true);
            }
        }

        private async void ServerStatusButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            await RefreshServerStatusAsync();
        }

        private async Task RefreshServerStatusAsync()
        {
            if (ServerStatusButton == null) return;

            ServerStatusButton.IsEnabled = false;
            ServerStatusDot.Fill = new SolidColorBrush(Color.Parse("#9CA3AF"));
            ServerStatusText.Text = L.Get("ServerStatus_Checking");

            var status = await ServerStatusService.FetchAsync();

            Dispatcher.UIThread.Post(() =>
            {
                (string hex, string label) = status.Health switch
                {
                    ServerHealth.Online => ("#10B981", L.Get("ServerStatus_Online")),
                    ServerHealth.Issues => ("#F59E0B", L.Get("ServerStatus_Issues")),
                    ServerHealth.Offline => ("#EF4444", L.Get("ServerStatus_Offline")),
                    _ => ("#9CA3AF", L.Get("ServerStatus_Unknown"))
                };

                ServerStatusDot.Fill = new SolidColorBrush(Color.Parse(hex));
                ServerStatusText.Text = label;

                string tip = L.Get("ServerStatus_Tooltip");
                if (!string.IsNullOrWhiteSpace(status.Message))
                    tip += "\n" + status.Message;
                ToolTip.SetTip(ServerStatusButton, tip);

                ServerStatusButton.IsEnabled = true;
            });
        }

        private object GetSetting(string key, object defaultValue = null)
        {
            return SettingsStore.Get(key, defaultValue);
        }

        private void SetSetting(string key, object value)
        {
            if (!SettingsStore.Set(key, value))
            {
                AppendLog(
                    L.Format(
                        "Log_CouldNotSaveSetting",
                        key,
                        SettingsStore.LastError?.Message ?? ""),
                    true);
            }
        }

        private double GetAutoExitDelaySeconds()
        {
            object raw = GetSetting(
                "AutoExitDelaySeconds",
                SettingsPage.DefaultAutoExitDelaySeconds);

            double seconds = raw switch
            {
                double d => d,
                int i => i,
                string s when double.TryParse(
                    s,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var parsed) => parsed,
                _ => SettingsPage.DefaultAutoExitDelaySeconds
            };

            return Math.Clamp(seconds, 0, 60);
        }

        private string MaskEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@"))
            {
                return "••••••••••••";
            }

            var parts = email.Split('@', 2, StringSplitOptions.None);
            string name = parts[0];
            string domain = parts[1];

            if (name.Length <= 2)
                return $"•••@{domain}";

            return $"{name[0]}••••••{name[^1]}@{domain}";
        }

        private void LoadData()
        {
            try
            {
                string edPath = GetSetting("EdInstallPath")?.ToString();

                bool hideEmails = SettingsStore.GetBool("HideEmails", true);

                if (!GameLocator.IsValidInstallDir(edPath))
                {
                    string detected = GameLocator.FindInstallDir();
                    if (!string.IsNullOrEmpty(detected))
                    {
                        edPath = detected;
                        SetSetting("EdInstallPath", edPath);
                        AppendLog(L.Format("Log_AutoDetectedPath", edPath));
                    }
                }

                if (string.IsNullOrWhiteSpace(edPath) || !Directory.Exists(edPath))
                {
                    AppendLog(L.Get("Log_InstallPathNotSet"), true);
                    return;
                }

                var store = CredStore.FromEdInstallDir(edPath);
                var savedAccounts = store.ListAccounts().ToList();

                ApplySavedAccountOrder(savedAccounts);

                foreach (var account in savedAccounts)
                {
                    string displayEmail = hideEmails
                        ? MaskEmail(account.Email)
                        : account.Email;

                    Accounts.Add(new Account
                    {
                        ProfileName = account.Profile,
                        Email = displayEmail
                    });
                }

                SaveAccountOrder();

                if (Accounts.Count > 0)
                    AccountsListView.SelectedIndex = 0;

                var installedProducts = GameLocator.EnumerateProducts(edPath);

                foreach (var product in installedProducts)
                    Products.Add(product);

                _isLoadingData = true;
                try
                {
                    ProductComboBox.SelectedIndex = ResolvePreferredProductIndex();
                }
                finally
                {
                    _isLoadingData = false;
                }

                AppendLog(L.Format("Log_LoadedProfiles", Accounts.Count, Products.Count));
            }
            catch (Exception ex)
            {
                AppendLog(L.Format("Log_ErrorLoadingData", ex.Message), true);
            }
        }

        private void ApplySavedAccountOrder(List<(string Profile, string Email)> accounts)
        {
            var savedOrder = ReadSavedAccountOrder();
            var savedPositions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < savedOrder.Count; i++)
            {
                string profile = savedOrder[i];
                if (!savedPositions.ContainsKey(profile))
                    savedPositions.Add(profile, i);
            }

            accounts.Sort((left, right) =>
            {
                bool leftExists = savedPositions.TryGetValue(left.Profile, out int leftPosition);
                bool rightExists = savedPositions.TryGetValue(right.Profile, out int rightPosition);

                if (leftExists && rightExists)
                    return leftPosition.CompareTo(rightPosition);

                if (leftExists)
                    return -1;

                if (rightExists)
                    return 1;

                return string.Compare(left.Profile, right.Profile, StringComparison.OrdinalIgnoreCase);
            });
        }

        private List<string> ReadSavedAccountOrder()
        {
            object raw = SettingsStore.Get(AccountOrderSetting, null);

            if (raw is JsonElement element && element.ValueKind == JsonValueKind.Array)
            {
                var result = new List<string>();
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                        continue;

                    string value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        result.Add(value);
                }
                return result;
            }

            if (raw is IEnumerable<string> values)
            {
                return values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            }

            return new List<string>();
        }

        private void SaveAccountOrder()
        {
            var order = Accounts
                .Select(account => account.ProfileName)
                .Where(profile => !string.IsNullOrWhiteSpace(profile))
                .ToList();

            SetSetting(AccountOrderSetting, order);
        }

        private void MoveAccount(Account account, int offset)
        {
            if (account == null)
                return;

            int currentIndex = Accounts.IndexOf(account);
            if (currentIndex < 0)
                return;

            int newIndex = currentIndex + offset;
            if (newIndex < 0 || newIndex >= Accounts.Count)
                return;

            Accounts.Move(currentIndex, newIndex);
            AccountsListView.SelectedItem = account;

            SaveAccountOrder();
        }

        private void MoveAccountUp_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            if (sender is Button button && button.Tag is Account account)
                MoveAccount(account, -1);
        }

        private void MoveAccountDown_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            if (sender is Button button && button.Tag is Account account)
                MoveAccount(account, 1);
        }

        private int ResolvePreferredProductIndex()
        {
            if (Products.Count == 0)
                return -1;

            string preferred = GetSetting("PreferredVersion")?.ToString();

            if (!string.IsNullOrWhiteSpace(preferred))
            {
                for (int i = 0; i < Products.Count; i++)
                {
                    if (string.Equals(Products[i].Filter, preferred, StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog(L.Format("Log_RestoredVersion", Products[i].Name));
                        return i;
                    }
                }

                AppendLog(L.Format("Log_SavedVersionMissing", preferred), true);
            }

            return 0;
        }

        private void ProductComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingData)
                return;

            if (ProductComboBox.SelectedItem is not InstalledProduct product)
                return;

            if (string.IsNullOrWhiteSpace(product.Filter))
                return;

            SetSetting("PreferredVersion", product.Filter);
        }

        private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as MenuItem;
            var accountToDelete = menuItem?.DataContext as Account;

            if (accountToDelete == null)
                return;

            var dialog = new ContentDialog
            {
                Title = L.Get("Overview_DeleteAccount"),
                Content = L.Format("Overview_DeleteConfirm", accountToDelete.ProfileName),
                PrimaryButtonText = L.Get("Common_Delete"),
                CloseButtonText = L.Get("Common_Cancel")
            };

            var result = await dialog.ShowAsync(App.MainWindowInstance);
            if (result != ContentDialogResult.Primary)
                return;

            try
            {
                string edPath = GetSetting("EdInstallPath")?.ToString();
                if (string.IsNullOrWhiteSpace(edPath))
                    return;

                var store = CredStore.FromEdInstallDir(edPath);
                store.Delete(store.CredPathForProfile(accountToDelete.ProfileName));

                Accounts.Remove(accountToDelete);
                SaveAccountOrder();

                AppendLog(L.Format("Log_DeletedAccount", accountToDelete.ProfileName));
            }
            catch (Exception ex)
            {
                AppendLog(L.Format("Log_ErrorDeletingAccount", ex.Message), true);
            }
        }

        private async void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            var selectedAccount = AccountsListView.SelectedItem as Account;
            if (selectedAccount == null)
            {
                AppendLog(L.Get("Log_NoAccountSelected"), true);
                return;
            }

            var selectedProduct = ProductComboBox.SelectedItem as InstalledProduct;
            if (selectedProduct == null)
            {
                AppendLog(L.Get("Log_NoProductSelected"), true);
                return;
            }

            string edPath = GetSetting("EdInstallPath")?.ToString() ?? "";
            if (!GameLocator.IsValidInstallDir(edPath))
            {
                AppendLog(L.Get("Log_InstallPathNotSet"), true);
                return;
            }

            bool autoExit = SettingsStore.GetBool("AutoExit", false);
            double autoExitDelay = GetAutoExitDelaySeconds();
            bool vrMode = VrModeCheckBox.IsChecked == true;

            object rawGameLang = SettingsStore.Get("GameLanguage", null);
            string gameLang = rawGameLang != null
                ? rawGameLang.ToString()
                : MinEdLauncherSettings.GetLanguage();

            LaunchButton.IsEnabled = false;
            try
            {
                var request = new GameLaunchRequest(
                    EdInstallDir: edPath,
                    ProfileName: selectedAccount.ProfileName,
                    Product: selectedProduct,
                    VrMode: vrMode,
                    GameLanguage: string.IsNullOrWhiteSpace(gameLang) ? null : gameLang);

                var result = await GameLauncher.LaunchAsync(request, (msg, isErr) => AppendLog(msg, isErr));

                if (!result.Success)
                {
                    AppendLog(L.Format("Log_LaunchFailed", result.ErrorMessage ?? "Unknown error"), true);
                    return;
                }

                if (SettingsStore.GetBool("ShowLocFixLogs", false))
                {
                    string productDir = Path.Combine(edPath, "Products", selectedProduct.DirectoryName);
                    StartLocFixLogTail(productDir, result.ProcessId);
                }

                if (autoExit)
                {
                    AppendLog(L.Format("Log_AutoExitClosing", autoExitDelay));
                    _ = ExitAfterDelayAsync(autoExitDelay);
                }
            }
            catch (Exception ex)
            {
                AppendLog(L.Format("Log_LaunchFailed", ex.Message), true);
            }
            finally
            {
                LaunchButton.IsEnabled = true;
            }
        }

        private void StopLocFixLogTail()
        {
            try { _locFixLogCts?.Cancel(); } catch { }
            _locFixLogCts?.Dispose();
            _locFixLogCts = null;
        }

        private void StartLocFixLogTail(string productDir, int? gamePid)
        {
            StopLocFixLogTail();

            string logPath = Path.Combine(productDir, LocFixConfig.LogFileName);
            string dllPath = Path.Combine(productDir, LocFixConfig.HookDllFileName);
            if (!File.Exists(dllPath) && !File.Exists(logPath))
                return;

            var cts = new CancellationTokenSource();
            _locFixLogCts = cts;
            var token = cts.Token;

            _ = Task.Run(async () =>
            {
                long position = 0;
                DateTime launchUtc = DateTime.UtcNow;
                bool waitedForRotation = false;

                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (File.Exists(logPath))
                        {
                            var info = new FileInfo(logPath);

                            // Wait briefly for XINPUT9_1_0.dll to rotate/create the fresh log on startup
                            if (!waitedForRotation && info.LastWriteTimeUtc < launchUtc.AddSeconds(-1))
                            {
                                if ((DateTime.UtcNow - launchUtc).TotalSeconds < 6)
                                {
                                    await Task.Delay(250, token).ConfigureAwait(false);
                                    continue;
                                }
                                position = info.Length;
                                waitedForRotation = true;
                            }
                            else
                            {
                                waitedForRotation = true;
                            }

                            if (info.Length < position)
                                position = 0; // File was rotated/truncated

                            if (info.Length > position)
                            {
                                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                                fs.Seek(position, SeekOrigin.Begin);
                                using var reader = new StreamReader(fs, Encoding.UTF8);
                                string line;
                                while ((line = await reader.ReadLineAsync(token).ConfigureAwait(false)) != null)
                                {
                                    if (!string.IsNullOrWhiteSpace(line))
                                    {
                                        bool isErr = line.Contains("[ERR]", StringComparison.OrdinalIgnoreCase)
                                            || line.Contains("[CRASH]", StringComparison.OrdinalIgnoreCase)
                                            || line.Contains("FAIL", StringComparison.OrdinalIgnoreCase);
                                        AppendLog($"[LocFix] {line}", isErr);
                                    }
                                }
                                position = fs.Position;
                            }
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { }

                    if (gamePid.HasValue)
                    {
                        try
                        {
                            using var p = Process.GetProcessById(gamePid.Value);
                            if (p.HasExited) break;
                        }
                        catch (ArgumentException) { break; }
                        catch { }
                    }

                    try { await Task.Delay(350, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }, token);
        }

        private async Task ExitAfterDelayAsync(double delaySeconds)
        {
            if (delaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
            }

            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                        desktop.Shutdown();
                    else
                        Environment.Exit(0);
                }
                catch
                {
                    Environment.Exit(0);
                }
            });
        }

        private void AppendLog(string message, bool isError = false)
        {
            string time = DateTime.Now.ToString("HH:mm:ss");

            Dispatcher.UIThread.Post(() =>
            {
                string prefix = isError ? "[ERR] " : "";
                LogTextBlock.Text = (LogTextBlock.Text ?? string.Empty) + $"[{time}] {prefix}{message}\n";
                LogScrollViewer?.ScrollToEnd();
            });
        }

        private async void CopyConsole_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            if (string.IsNullOrEmpty(LogTextBlock.Text))
                return;

            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(LogTextBlock.Text);
                AppendLog(L.Get("Log_ConsoleCopied"));
            }
        }

        private async void SaveConsole_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            if (string.IsNullOrEmpty(LogTextBlock.Text))
                return;

            try
            {
                var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
                if (storageProvider == null)
                    return;

                var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    SuggestedFileName = $"ED_Launcher_Log_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
                    DefaultExtension = "txt",
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType(L.Get("Overview_TextFileType"))
                        {
                            Patterns = new[] { "*.txt" }
                        }
                    }
                });

                if (file == null)
                    return;

                await using var stream = await file.OpenWriteAsync();
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(LogTextBlock.Text);

                AppendLog(L.Format("Log_LogSaved", file.Name));
            }
            catch (Exception ex)
            {
                AppendLog(L.Format("Log_FailedToSaveLog", ex.Message), true);
            }
        }

        private void ClearConsole_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            LogTextBlock.Text = string.Empty;
            AppendLog(L.Get("Log_ConsoleCleared"));
        }
    }

    public sealed class Account
    {
        public string ProfileName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }
}
