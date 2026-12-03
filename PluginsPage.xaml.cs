using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using EDAccountSwitcher.Core;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed class PluginListItem
    {
        public DiscoveredPlugin Plugin { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public bool HasDescription => !string.IsNullOrEmpty(Description);
        public string VersionLabel { get; init; } = string.Empty;
        public string HotkeyLabel { get; init; } = string.Empty;
        public bool HasHotkey => !string.IsNullOrEmpty(HotkeyLabel);
        public string VersionMismatchLabel { get; init; } = string.Empty;
        public bool HasVersionMismatch => !string.IsNullOrEmpty(VersionMismatchLabel);
        public string MetaLine { get; init; } = string.Empty;
        public bool IsEnabled { get; set; }
        public string OnLabel { get; init; } = string.Empty;
        public string OffLabel { get; init; } = string.Empty;
    }

    public sealed partial class PluginsPage : UserControl
    {
        private sealed record ProductDirTarget(string Label, string DirectoryPath);

        private readonly List<ProductDirTarget> _targets = new();
        private List<PluginListItem> _currentItems = new();
        private string _activeProductDir;
        private bool _isLoading = true;
        private bool _suppressToggleEvents;

        public PluginsPage()
        {
            InitializeComponent();
            ToolTip.SetTip(OpenPluginsDirButton, L.Get("Plugins_OpenFolderTooltip"));
            ToolTip.SetTip(RefreshButton, L.Get("Plugins_RefreshTooltip"));
            LoadTargets();
        }

        private void LoadTargets()
        {
            _isLoading = true;
            _targets.Clear();

            string edPath = SettingsStore.GetString("EdInstallPath", null);
            if (!GameLocator.IsValidInstallDir(edPath))
                edPath = GameLocator.FindInstallDir();

            if (GameLocator.IsValidInstallDir(edPath))
            {
                var products = GameLocator.EnumerateProducts(edPath);
                var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var product in products)
                {
                    if (string.IsNullOrWhiteSpace(product.DirectoryName))
                        continue;

                    if (!seenDirs.Add(product.DirectoryName))
                        continue;

                    string fullDir = Path.Combine(edPath, "Products", product.DirectoryName);
                    if (Directory.Exists(fullDir))
                        _targets.Add(new ProductDirTarget($"{product.Name} ({product.DirectoryName})", fullDir));
                }
            }

            TargetDirComboBox.ItemsSource = _targets.Select(t => t.Label).ToList();

            if (_targets.Count == 0)
            {
                _activeProductDir = null;
                OpenPluginsDirButton.IsEnabled = false;
                RefreshButton.IsEnabled = false;
                InstallPluginButton.IsEnabled = false;
                CorePluginCard.IsVisible = false;
                PluginsSummaryText.Text = string.Empty;
                _currentItems = new List<PluginListItem>();
                PluginsItemsControl.ItemsSource = _currentItems;
                EmptyStateCard.IsVisible = false;

                LoaderWarningBar.Severity = InfoBarSeverity.Warning;
                LoaderWarningBar.Title = L.Get("LocFix_NoGameTitle");
                LoaderWarningBar.Message = L.Get("LocFix_NoGameMessage");
                LoaderWarningBar.IsVisible = true;
                LoaderWarningBar.IsOpen = true;
                _isLoading = false;
                return;
            }

            OpenPluginsDirButton.IsEnabled = true;
            RefreshButton.IsEnabled = true;
            InstallPluginButton.IsEnabled = true;
            CorePluginCard.IsVisible = true;
            TargetDirComboBox.SelectedIndex = 0;
            _isLoading = false;

            LoadPluginsForSelectedTarget();
        }

        private void LoadPluginsForSelectedTarget()
        {
            int idx = TargetDirComboBox.SelectedIndex;
            if (idx < 0 || idx >= _targets.Count)
                return;

            _activeProductDir = _targets[idx].DirectoryPath;

            var status = LocFixConfig.InspectDirectory(_activeProductDir);
            UpdateCoreCard(status);

            if (!status.HasHookDll)
            {
                LoaderWarningBar.Severity = InfoBarSeverity.Warning;
                LoaderWarningBar.Title = L.Get("Plugins_LoaderMissingTitle");
                LoaderWarningBar.Message = L.Get("Plugins_LoaderMissingMessage");
                LoaderWarningBar.IsVisible = true;
                LoaderWarningBar.IsOpen = true;
            }
            else
            {
                LoaderWarningBar.IsOpen = false;
                LoaderWarningBar.IsVisible = false;
            }

            var config = LocFixConfig.LoadFromDirectory(_activeProductDir);
            var plugins = PluginManager.DiscoverPlugins(_activeProductDir, config);

            RenderPlugins(plugins);
        }

        private void UpdateCoreCard(LocFixInstallStatus status)
        {
            CoreStatusDot.Fill = new SolidColorBrush(Color.Parse(status.HasHookDll ? "#10B981" : "#6B7280"));
            if (!status.HasHookDll)
            {
                CoreVersionText.Text = L.Get("LocFix_VersionNotInstalled");
            }
            else if (status.InstalledVersion != null)
            {
                CoreVersionText.Text = $"v{status.InstalledVersion.Major}.{status.InstalledVersion.Minor}.{Math.Max(0, status.InstalledVersion.Build)}";
            }
            else
            {
                CoreVersionText.Text = L.Get("LocFix_VersionInstalledUnknown");
            }
        }

        private void RenderPlugins(IReadOnlyList<DiscoveredPlugin> plugins)
        {
            _suppressToggleEvents = true;
            try
            {
                bool preferRussian = L.ActiveLanguageTag is "ru" or "be";
                string onLabel = L.Get("Settings_On");
                string offLabel = L.Get("Settings_Off");

                _currentItems = plugins.Select(plugin => new PluginListItem
                {
                    Plugin = plugin,
                    DisplayName = preferRussian ? plugin.NameRu : plugin.NameEn,
                    Description = preferRussian ? plugin.DescRu : plugin.DescEn,
                    VersionLabel = "v" + plugin.Version.TrimStart('v', 'V'),
                    HotkeyLabel = plugin.HotkeyVk.HasValue ? LocFixConfig.FormatVirtualKey(plugin.HotkeyVk.Value) : string.Empty,
                    VersionMismatchLabel = plugin.HasGameVersionMismatch ? $"⚠ ED {plugin.TargetGameVersion}" : string.Empty,
                    MetaLine = plugin.HooksTotal > 0
                        ? $"{plugin.Id}  •  {L.Format("Plugins_HooksCount", plugin.HooksTotal)}  •  {plugin.RelativePath}"
                        : $"{plugin.Id}  •  {plugin.RelativePath}",
                    IsEnabled = plugin.IsEnabled,
                    OnLabel = onLabel,
                    OffLabel = offLabel
                }).ToList();

                PluginsItemsControl.ItemsSource = _currentItems;
                EmptyStateCard.IsVisible = _currentItems.Count == 0;
                UpdateSummaryText();
            }
            finally
            {
                _suppressToggleEvents = false;
            }
        }

        private void UpdateSummaryText()
        {
            int enabledCount = _currentItems.Count(p => p.IsEnabled);
            PluginsSummaryText.Text = L.Format("Plugins_Summary", _currentItems.Count, enabledCount);
        }

        private void CorePluginCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            SoundHelper.PlayClick();
            SubPageHost.Content = new LocFixPage(_activeProductDir, ReturnToList);
        }

        private void PluginCard_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            // Clicking the ToggleSwitch should toggle, not drill down
            if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<ToggleSwitch>() != null)
                return;

            if (sender is not Border border || border.Tag is not PluginListItem item)
                return;

            SoundHelper.PlayClick();
            SubPageHost.Content = new PluginDetailView(
                item.Plugin,
                _activeProductDir,
                ReturnToList,
                deletedName =>
                {
                    ReturnToList();
                    ShowBanner(InfoBarSeverity.Success, L.Format("Plugins_Deleted", deletedName), null);
                });
        }

        private void ReturnToList()
        {
            SubPageHost.Content = ListViewRoot;
            LoadPluginsForSelectedTarget();
        }

        private void PluginToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressToggleEvents)
                return;

            if (sender is not ToggleSwitch toggle || toggle.Tag is not PluginListItem item)
                return;

            bool newEnabled = toggle.IsChecked == true;
            if (newEnabled == item.IsEnabled)
                return;

            if (string.IsNullOrEmpty(_activeProductDir))
                return;

            SoundHelper.PlayClick();
            if (!PluginManager.SetPluginEnabled(_activeProductDir, item.Plugin, newEnabled, out string error))
            {
                _suppressToggleEvents = true;
                toggle.IsChecked = item.IsEnabled;
                _suppressToggleEvents = false;
                ShowBanner(InfoBarSeverity.Error, L.Get("Settings_SaveFailedTitle"), error);
                return;
            }

            item.IsEnabled = newEnabled;
            LoadPluginsForSelectedTarget();
        }

        private async void InstallPluginButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (string.IsNullOrEmpty(_activeProductDir))
                return;

            var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storageProvider == null)
                return;

            var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.Get("Plugins_InstallButton"),
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("ED RU FIX Plugin (.dll, .zip)")
                    {
                        Patterns = new[] { "*.dll", "*.zip" }
                    }
                }
            });

            if (files == null || files.Count == 0)
                return;

            int installedCount = 0;
            string lastError = null;
            string lastName = null;
            bool preferRussian = L.ActiveLanguageTag is "ru" or "be";

            foreach (var file in files)
            {
                string localPath = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(localPath))
                    continue;

                try
                {
                    var probe = PluginManager.InstallFromFile(_activeProductDir, localPath);
                    installedCount++;
                    lastName = preferRussian ? probe.NameRu : probe.NameEn;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            LoadPluginsForSelectedTarget();

            if (installedCount > 0 && lastError == null)
            {
                string title = installedCount == 1
                    ? L.Format("Plugins_InstalledOne", lastName)
                    : L.Format("Plugins_InstalledMany", installedCount);
                ShowBanner(InfoBarSeverity.Success, title, null);
            }
            else if (lastError != null)
            {
                ShowBanner(InfoBarSeverity.Error, L.Get("Plugins_InstallFailed"), lastError);
            }
        }

        private void OpenPluginsDirButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (string.IsNullOrEmpty(_activeProductDir))
                return;

            string pluginsDir = PluginManager.GetPluginsDirectory(_activeProductDir);
            try
            {
                Directory.CreateDirectory(pluginsDir);
                Process.Start(new ProcessStartInfo
                {
                    FileName = pluginsDir,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            LoadPluginsForSelectedTarget();
        }

        private void TargetDirComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            SoundHelper.PlayClick();
            LoadPluginsForSelectedTarget();
        }

        private void ShowBanner(InfoBarSeverity severity, string title, string message)
        {
            StatusInfoBar.Severity = severity;
            StatusInfoBar.Title = title;
            StatusInfoBar.Message = message ?? string.Empty;
            StatusInfoBar.IsVisible = true;
            StatusInfoBar.IsOpen = true;
        }

        private void InfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        {
            sender.IsVisible = false;
        }
    }
}
