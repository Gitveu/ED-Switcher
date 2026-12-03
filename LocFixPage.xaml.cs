using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using EDAccountSwitcher.Core;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class LocFixPage : UserControl
    {
        private sealed record ProductDirTarget(string Label, string DirectoryPath);
        private sealed record MonitorOption(string Label, int Left, int Top, int Width, int Height)
        {
            public override string ToString() => Label;
        }

        private readonly List<ProductDirTarget> _targets = new();
        private readonly List<MonitorOption> _monitors = new();
        private string _activeProductDir;
        private int _currentHotkeyVk = 0x75; // F6
        private bool _isCapturingHotkey;
        private bool _isLoading = true;
        private LocFixReleaseInfo _latestRelease;
        private TopLevel _attachedTopLevel;
        private readonly Action _onBackRequested;

        public LocFixPage() : this(null, null)
        {
        }

        public LocFixPage(string initialProductDir, Action onBackRequested)
        {
            InitializeComponent();
            _onBackRequested = onBackRequested;
            BackToPluginsButton.IsVisible = onBackRequested != null;
            ToolTip.SetTip(OpenDirButton, L.Get("Overview_OpenProductDir"));
            ToolTip.SetTip(CheckFixUpdatesButton, L.Get("LocFix_CheckUpdatesTooltip"));
            Unloaded += (_, _) => StopHotkeyCapture();
            LoadMonitors();
            LoadTargets(initialProductDir);
        }

        private void BackToPluginsButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            StopHotkeyCapture();
            _onBackRequested?.Invoke();
        }

        private void LoadMonitors()
        {
            _monitors.Clear();
            var allScreens = App.MainWindowInstance?.Screens?.All;
            if (allScreens == null || allScreens.Count == 0)
                return;

            int primaryIdx = 0;
            for (int i = 0; i < allScreens.Count; i++)
            {
                var s = allScreens[i];
                var b = s.Bounds;
                string tag = s.IsPrimary ? $" ({L.Get("LocFix_MonitorPrimary")})" : "";
                string label = $"{L.Get("LocFix_MonitorLabel")} {i + 1} — {b.Width}×{b.Height}{tag}";
                _monitors.Add(new MonitorOption(label, b.X, b.Y, b.Width, b.Height));
                if (s.IsPrimary)
                    primaryIdx = i;
            }

            MonitorComboBox.ItemsSource = _monitors;
            MonitorComboBox.SelectedIndex = primaryIdx;
            MonitorComboBox.IsVisible = _monitors.Count > 1;
        }

        private void LoadTargets(string preferredProductDir = null)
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
                ConfigSectionsPanel.IsEnabled = false;
                OpenDirButton.IsEnabled = false;
                CheckFixUpdatesButton.IsEnabled = false;
                InstallUpdateButton.IsVisible = false;
                InstalledVersionText.Text = L.Get("LocFix_VersionNotInstalled");
                HookStatusBar.Severity = InfoBarSeverity.Warning;
                HookStatusBar.Title = L.Get("LocFix_NoGameTitle");
                HookStatusBar.Message = L.Get("LocFix_NoGameMessage");
                HookStatusBar.IsVisible = true;
                HookStatusBar.IsOpen = true;
                UpdateDots(new LocFixInstallStatus(false, false, false, false, false, false, false, null));
                _isLoading = false;
                return;
            }

            ConfigSectionsPanel.IsEnabled = true;
            OpenDirButton.IsEnabled = true;
            CheckFixUpdatesButton.IsEnabled = true;

            int preferredIdx = 0;
            if (!string.IsNullOrWhiteSpace(preferredProductDir))
            {
                int found = _targets.FindIndex(t => string.Equals(t.DirectoryPath, preferredProductDir, StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                    preferredIdx = found;
            }
            TargetDirComboBox.SelectedIndex = preferredIdx;
            _isLoading = false;

            LoadSelectedTarget();
            _ = CheckFixUpdatesAsync();
        }

        private void LoadSelectedTarget()
        {
            int idx = TargetDirComboBox.SelectedIndex;
            if (idx < 0 || idx >= _targets.Count)
                return;

            StopHotkeyCapture();
            _isLoading = true;
            _activeProductDir = _targets[idx].DirectoryPath;

            var status = LocFixConfig.InspectDirectory(_activeProductDir);
            UpdateDots(status);
            UpdateVersionLabel(status);

            if (!status.HasHookDll)
            {
                HookStatusBar.Severity = InfoBarSeverity.Informational;
                HookStatusBar.Title = L.Get("LocFix_NotInstalledTitle");
                HookStatusBar.Message = L.Get("LocFix_NotInstalledMessage");
                HookStatusBar.IsVisible = true;
                HookStatusBar.IsOpen = true;
            }
            else
            {
                HookStatusBar.IsOpen = false;
                HookStatusBar.IsVisible = false;
            }

            var cfg = LocFixConfig.LoadFromDirectory(_activeProductDir);
            ApplyConfigToUi(cfg);
            _isLoading = false;
        }

        private void UpdateVersionLabel(LocFixInstallStatus status)
        {
            if (!status.HasHookDll)
            {
                InstalledVersionText.Text = L.Get("LocFix_VersionNotInstalled");
            }
            else if (status.InstalledVersion != null)
            {
                InstalledVersionText.Text = $"v{status.InstalledVersion.Major}.{status.InstalledVersion.Minor}.{Math.Max(0, status.InstalledVersion.Build)}";
            }
            else
            {
                InstalledVersionText.Text = L.Get("LocFix_VersionInstalledUnknown");
            }
        }

        private void ApplyConfigToUi(LocFixConfig cfg)
        {
            EnableLocToggle.IsChecked = cfg.EnableLoc;
            EnableRawToggle.IsChecked = cfg.EnableRaw;
            AutoRuOnlyToggle.IsChecked = cfg.AutoRuOnly;
            CustomFontsToggle.IsChecked = cfg.CustomFonts;
            DisableFontFixToggle.IsChecked = cfg.DisableFontFix;
            DebugDumpToggle.IsChecked = cfg.DebugDump;
            FovFixToggle.IsChecked = cfg.UiFovFix;
            FovCurveBox.Value = cfg.UiFovCurve;
            FovCurvePanel.IsVisible = cfg.UiFovFix;
            OverlayXBox.Value = cfg.OverlayX;
            OverlayYBox.Value = cfg.OverlayY;

            _currentHotkeyVk = cfg.HotkeyVk;
            UpdateHotkeyButtonText();

            SelectComboByTag(UiLangComboBox, cfg.UiLangEn ? "1" : "0");
            SelectComboByTag(OverlayLangComboBox, cfg.OverlayLang.ToString());
        }

        private void UpdateHotkeyButtonText()
        {
            if (_isCapturingHotkey)
            {
                HotkeyBindButton.Content = L.Get("LocFix_HotkeyPressPrompt");
                HotkeyBindButton.Classes.Add("accent");
            }
            else
            {
                HotkeyBindButton.Content = LocFixConfig.FormatVirtualKey(_currentHotkeyVk);
                HotkeyBindButton.Classes.Remove("accent");
            }
        }

        private static void SelectComboByTag(ComboBox combo, string tag)
        {
            foreach (var item in combo.Items)
            {
                if (item is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = cbi;
                    return;
                }
            }
        }

        private void UpdateDots(LocFixInstallStatus status)
        {
            var ok = new SolidColorBrush(Color.Parse("#10B981"));
            var missing = new SolidColorBrush(Color.Parse("#6B7280"));

            DotHookDll.Fill = status.HasHookDll ? ok : missing;
            DotLocPatch.Fill = status.HasLocPatch ? ok : missing;
            DotRawPatch.Fill = status.HasRawPatch ? ok : missing;
            DotCustomFonts.Fill = status.HasCustomFonts ? ok : missing;
            DotEnPack.Fill = status.HasEnPack ? ok : missing;
            DotRuPack.Fill = status.HasRuPack ? ok : missing;
        }

        private LocFixConfig ReadConfigFromUi()
        {
            int uiLangEn = (UiLangComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "1" ? 1 : 0;
            int overlayLang = int.TryParse((OverlayLangComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var ol) ? ol : 0;

            double curve = double.IsNaN(FovCurveBox.Value) ? 0.15 : Math.Clamp(FovCurveBox.Value, 0.0, 0.6);
            int ox = double.IsNaN(OverlayXBox.Value) ? 16 : (int)Math.Round(OverlayXBox.Value);
            int oy = double.IsNaN(OverlayYBox.Value) ? 16 : (int)Math.Round(OverlayYBox.Value);

            var existing = LocFixConfig.LoadFromDirectory(_activeProductDir);
            var cfg = new LocFixConfig
            {
                ConfigVersion = LocFixConfig.CurrentConfigVersion,
                EnableLoc = EnableLocToggle.IsChecked == true,
                EnableRaw = EnableRawToggle.IsChecked == true,
                AutoRuOnly = AutoRuOnlyToggle.IsChecked == true,
                CustomFonts = CustomFontsToggle.IsChecked == true,
                DisableFontFix = DisableFontFixToggle.IsChecked == true,
                DebugDump = DebugDumpToggle.IsChecked == true,
                UiLangEn = uiLangEn != 0,
                UiFovFix = FovFixToggle.IsChecked == true,
                UiFovCurve = curve,
                OverlayLang = overlayLang,
                OverlayX = ox,
                OverlayY = oy,
                HotkeyVk = _currentHotkeyVk
            };

            foreach (var kv in existing.PluginStates)
                cfg.PluginStates[kv.Key] = kv.Value;
            foreach (var kv in existing.PluginHotkeys)
                cfg.PluginHotkeys[kv.Key] = kv.Value;

            return cfg;
        }

        private void PersistCurrentConfig()
        {
            if (_isLoading || string.IsNullOrEmpty(_activeProductDir))
                return;

            var cfg = ReadConfigFromUi();
            if (!LocFixConfig.SaveToDirectory(_activeProductDir, cfg, out string error))
            {
                SaveErrorBar.Title = L.Get("Settings_SaveFailedTitle");
                SaveErrorBar.Message = error ?? "";
                SaveErrorBar.IsVisible = true;
                SaveErrorBar.IsOpen = true;
            }
            else if (SaveErrorBar.IsOpen)
            {
                SaveErrorBar.IsOpen = false;
                SaveErrorBar.IsVisible = false;
            }
        }

        // ---------- Press-to-bind hotkey capture ----------

        private void HotkeyBindButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (_isCapturingHotkey)
            {
                StopHotkeyCapture();
                return;
            }

            StartHotkeyCapture();
        }

        private void StartHotkeyCapture()
        {
            _attachedTopLevel = TopLevel.GetTopLevel(this);
            if (_attachedTopLevel == null) return;

            _isCapturingHotkey = true;
            UpdateHotkeyButtonText();
            _attachedTopLevel.AddHandler(InputElement.KeyDownEvent, OnCaptureKeyDown, RoutingStrategies.Tunnel);
        }

        private void StopHotkeyCapture()
        {
            if (!_isCapturingHotkey) return;

            _isCapturingHotkey = false;
            if (_attachedTopLevel != null)
            {
                _attachedTopLevel.RemoveHandler(InputElement.KeyDownEvent, OnCaptureKeyDown);
                _attachedTopLevel = null;
            }
            UpdateHotkeyButtonText();
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (!_isCapturingHotkey) return;

            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                StopHotkeyCapture();
                return;
            }

            int vk = KeyToVirtualKey(e.Key);
            if (vk < 8 || vk > 254)
                return;

            _currentHotkeyVk = vk;
            StopHotkeyCapture();
            PersistCurrentConfig();
        }

        internal static int KeyToVirtualKey(Key key)
        {
            if (key >= Key.A && key <= Key.Z)
                return 0x41 + (key - Key.A);
            if (key >= Key.D0 && key <= Key.D9)
                return 0x30 + (key - Key.D0);
            if (key >= Key.NumPad0 && key <= Key.NumPad9)
                return 0x60 + (key - Key.NumPad0);
            if (key >= Key.F1 && key <= Key.F24)
                return 0x70 + (key - Key.F1);

            return key switch
            {
                Key.Back => 0x08,
                Key.Tab => 0x09,
                Key.Return => 0x0D,
                Key.Pause => 0x13,
                Key.CapsLock => 0x14,
                Key.Space => 0x20,
                Key.PageUp => 0x21,
                Key.PageDown => 0x22,
                Key.End => 0x23,
                Key.Home => 0x24,
                Key.Left => 0x25,
                Key.Up => 0x26,
                Key.Right => 0x27,
                Key.Down => 0x28,
                Key.Insert => 0x2D,
                Key.Delete => 0x2E,
                Key.Multiply => 0x6A,
                Key.Add => 0x6B,
                Key.Subtract => 0x6D,
                Key.Decimal => 0x6E,
                Key.Divide => 0x6F,
                Key.NumLock => 0x90,
                Key.Scroll => 0x91,
                Key.OemSemicolon => 0xBA,
                Key.OemPlus => 0xBB,
                Key.OemComma => 0xBC,
                Key.OemMinus => 0xBD,
                Key.OemPeriod => 0xBE,
                Key.OemQuestion => 0xBF,
                Key.OemTilde => 0xC0,
                Key.OemOpenBrackets => 0xDB,
                Key.OemPipe => 0xDC,
                Key.OemCloseBrackets => 0xDD,
                Key.OemQuotes => 0xDE,
                _ => 0
            };
        }

        // ---------- 4 corner overlay presets ----------

        private void OverlayPreset_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (sender is not Button btn || btn.Tag is not string corner)
                return;

            int left = 0;
            int top = 0;
            int screenW = 1920;
            int screenH = 1080;

            if (MonitorComboBox.SelectedItem is MonitorOption selected)
            {
                left = selected.Left;
                top = selected.Top;
                screenW = selected.Width;
                screenH = selected.Height;
            }
            else
            {
                var primary = App.MainWindowInstance?.Screens?.Primary;
                if (primary != null)
                {
                    left = primary.Bounds.X;
                    top = primary.Bounds.Y;
                    screenW = primary.Bounds.Width;
                    screenH = primary.Bounds.Height;
                }
            }

            var (x, y) = LocFixConfig.ComputeCornerPreset(corner, left, top, screenW, screenH);
            _isLoading = true;
            OverlayXBox.Value = x;
            OverlayYBox.Value = y;
            _isLoading = false;
            PersistCurrentConfig();
        }

        // ---------- GitHub update / install ----------

        private async void CheckFixUpdatesButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            await CheckFixUpdatesAsync();
        }

        private async Task CheckFixUpdatesAsync()
        {
            if (string.IsNullOrEmpty(_activeProductDir))
                return;

            CheckFixUpdatesButton.IsEnabled = false;
            InstallUpdateButton.IsVisible = false;
            UpdateStatusText.Text = "— " + L.Get("Update_Checking");

            try
            {
                _latestRelease = await LocFixUpdater.CheckLatestAsync();
                var status = LocFixConfig.InspectDirectory(_activeProductDir);
                UpdateVersionLabel(status);

                if (_latestRelease == null)
                {
                    UpdateStatusText.Text = "— " + L.Get("Update_StatusUpToDate");
                }
                else if (!status.HasHookDll)
                {
                    UpdateStatusText.Text = "— " + L.Format("LocFix_ReleaseAvailable", _latestRelease.Tag);
                    InstallUpdateButton.Content = L.Format("LocFix_InstallVersion", _latestRelease.Tag);
                    InstallUpdateButton.IsVisible = true;
                }
                else if (status.InstalledVersion == null || _latestRelease.Version > status.InstalledVersion)
                {
                    UpdateStatusText.Text = "— " + L.Format("LocFix_ReleaseAvailable", _latestRelease.Tag);
                    InstallUpdateButton.Content = L.Format("LocFix_UpdateToVersion", _latestRelease.Tag);
                    InstallUpdateButton.IsVisible = true;
                }
                else
                {
                    UpdateStatusText.Text = "— " + L.Get("Update_StatusUpToDate");
                }
            }
            catch (Exception ex)
            {
                UpdateStatusText.Text = "— " + L.Get("Update_StatusFailed") + $" ({ex.Message})";
            }
            finally
            {
                CheckFixUpdatesButton.IsEnabled = true;
            }
        }

        private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (_latestRelease == null || string.IsNullOrEmpty(_activeProductDir))
                return;

            InstallUpdateButton.IsEnabled = false;
            CheckFixUpdatesButton.IsEnabled = false;
            UpdateProgressBar.IsVisible = true;
            UpdateProgressBar.IsIndeterminate = true;
            UpdateStatusText.Text = "— " + L.Get("Update_Starting");

            var progress = new Progress<double>(val =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateProgressBar.IsIndeterminate = false;
                    UpdateProgressBar.Value = val * 100.0;
                    UpdateStatusText.Text = "— " + L.Format("Update_Progress", (int)(val * 100));
                });
            });

            try
            {
                await LocFixUpdater.InstallAsync(_latestRelease, _activeProductDir, progress);
                var status = LocFixConfig.InspectDirectory(_activeProductDir);
                UpdateDots(status);
                UpdateVersionLabel(status);

                HookStatusBar.IsOpen = false;
                HookStatusBar.IsVisible = false;
                InstallUpdateButton.IsVisible = false;
                UpdateStatusText.Text = "— " + L.Get("LocFix_InstallSuccess");
            }
            catch (Exception ex)
            {
                SaveErrorBar.Title = L.Get("LocFix_InstallFailedTitle");
                SaveErrorBar.Message = ex.Message;
                SaveErrorBar.IsVisible = true;
                SaveErrorBar.IsOpen = true;
                UpdateStatusText.Text = "— " + L.Get("Update_StatusFailed");
            }
            finally
            {
                UpdateProgressBar.IsVisible = false;
                UpdateProgressBar.IsIndeterminate = false;
                UpdateProgressBar.Value = 0;
                InstallUpdateButton.IsEnabled = true;
                CheckFixUpdatesButton.IsEnabled = true;
            }
        }

        // ---------- Standard handlers ----------

        private void TargetDirComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            SoundHelper.PlayClick();
            LoadSelectedTarget();
            _ = CheckFixUpdatesAsync();
        }

        private void OpenDirButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (string.IsNullOrEmpty(_activeProductDir) || !Directory.Exists(_activeProductDir))
                return;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _activeProductDir,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void ConfigToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SoundHelper.PlayClick();
            PersistCurrentConfig();
        }

        private void FovFixToggle_Changed(object sender, RoutedEventArgs e)
        {
            FovCurvePanel.IsVisible = FovFixToggle.IsChecked == true;
            if (_isLoading) return;
            SoundHelper.PlayClick();
            PersistCurrentConfig();
        }

        private void ConfigCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            SoundHelper.PlayClick();
            PersistCurrentConfig();
        }

        private void ConfigNumber_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_isLoading) return;
            PersistCurrentConfig();
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            StopHotkeyCapture();
            _isLoading = true;
            var defaults = LocFixConfig.CreateDefault();
            ApplyConfigToUi(defaults);
            _isLoading = false;
            PersistCurrentConfig();
        }

        private void InfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        {
            sender.IsVisible = false;
        }
    }
}
