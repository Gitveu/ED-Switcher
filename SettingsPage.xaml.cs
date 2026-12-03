using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using EDAccountSwitcher.Core;
using EDAccountSwitcher.Localization;
using EDAccountSwitcher.Updating;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class SettingsPage : UserControl
    {
        private bool _isInitializing = true;
        private List<(string Code, string DisplayName)> _gameLanguages = new();

        public const double DefaultAutoExitDelaySeconds = 2.0;

        public SettingsPage()
        {
            InitializeComponent();
            LoadSettings();
            LoadGameLanguage();
            ShowVersion();
            InitUpdateCard();
            _isInitializing = false;

            if (InstallPathBox != null)
            {
                ValidateInstallPath(InstallPathBox.Text ?? "");
            }
        }

        // ---------- persistence ----------

        private void SetSetting(string key, object value)
        {
            if (!SettingsStore.Set(key, value))
                ShowSaveError();
        }

        private void ShowSaveError()
        {
            if (SaveErrorBar == null) return;

            SaveErrorBar.Title = L.Get("Settings_SaveFailedTitle");
            SaveErrorBar.Message = L.Format("Settings_SaveFailedMessage",
                                            SettingsStore.FilePath,
                                            SettingsStore.LastError?.Message ?? "");
            SaveErrorBar.IsVisible = true;
            SaveErrorBar.IsOpen = true;
        }

        private void InfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        {
            sender.IsVisible = false;
        }

        // ---------- loading ----------

        private void LoadSettings()
        {
            if (InstallPathBox != null)
            {
                string savedPath = SettingsStore.GetString("EdInstallPath", null);
                if (!GameLocator.IsValidInstallDir(savedPath))
                {
                    string detected = GameLocator.FindInstallDir();
                    if (!string.IsNullOrEmpty(detected))
                    {
                        savedPath = detected;
                        SetSetting("EdInstallPath", savedPath);
                    }
                }

                InstallPathBox.Text = savedPath
                    ?? @"C:\Program Files (x86)\Steam\steamapps\common\Elite Dangerous";
            }

            if (HideEmailToggle != null)
                HideEmailToggle.IsChecked = SettingsStore.GetBool("HideEmails", false);

            if (SoundToggle != null)
                SoundToggle.IsChecked = SettingsStore.GetBool("UiSounds", true);

            if (AutoExitToggle != null)
                AutoExitToggle.IsChecked = SettingsStore.GetBool("AutoExit", false);

            if (ShowLocFixLogsToggle != null)
                ShowLocFixLogsToggle.IsChecked = SettingsStore.GetBool("ShowLocFixLogs", false);

            bool placeholderUnlocked = SettingsStore.GetBool("PlaceholderUnlocked", false);
            if (PlaceholderDivider != null)
                PlaceholderDivider.IsVisible = placeholderUnlocked;
            if (PlaceholderRow != null)
                PlaceholderRow.IsVisible = placeholderUnlocked;
            if (PlaceholderToggle != null)
                PlaceholderToggle.IsChecked = placeholderUnlocked && SettingsStore.GetBool("PlaceholderEnabled", false);

            if (AutoExitDelayBox != null)
                AutoExitDelayBox.Value = ReadAutoExitDelaySeconds();

            UpdateAutoExitDelayVisibility();

            string savedTheme = SettingsStore.GetString("AppTheme", "Default");
            if (ThemeLightRadio != null && ThemeDarkRadio != null && ThemeSystemRadio != null)
            {
                ThemeLightRadio.IsChecked = savedTheme == "Light";
                ThemeDarkRadio.IsChecked = savedTheme == "Dark";
                ThemeSystemRadio.IsChecked = savedTheme != "Light" && savedTheme != "Dark";
            }

            LoadLanguageSetting();
        }

        private void LoadLanguageSetting()
        {
            if (LanguageComboBox == null) return;

            if (SystemLanguageItem != null)
            {
                string detected = L.DetectSystemLanguage() switch
                {
                    "ru" => L.Get("Settings_LanguageRussian"),
                    "be" => L.Get("Settings_LanguageBelarusian"),
                    _ => L.Get("Settings_LanguageEnglish")
                };

                SystemLanguageItem.Content = $"{L.Get("Settings_LanguageSystem")} ({detected})";
            }

            string saved = L.ToSettingValue(L.Selected);

            foreach (var item in LanguageComboBox.Items)
            {
                if (item is ComboBoxItem comboItem &&
                    string.Equals(comboItem.Tag?.ToString(), saved, StringComparison.OrdinalIgnoreCase))
                {
                    LanguageComboBox.SelectedItem = comboItem;
                    break;
                }
            }
        }

        private void LoadGameLanguage()
        {
            if (GameLanguageComboBox == null) return;

            string installPath = SettingsStore.GetString("EdInstallPath", "");
            _gameLanguages = GameLanguage.GetAvailableLanguages(installPath).ToList();
            object rawGameLang = SettingsStore.Get("GameLanguage", null);
            string currentLanguage = rawGameLang != null
                ? (string.IsNullOrWhiteSpace(rawGameLang.ToString()) ? null : rawGameLang.ToString())
                : MinEdLauncherSettings.GetLanguage();

            GameLanguageComboBox.ItemsSource = _gameLanguages.Select(l =>
            {
                string name = l.Code == null ? L.Get("Settings_GameLanguageDefault") : l.DisplayName;
                return $"{name}{(l.Code != null ? $" ({l.Code})" : "")}";
            }).ToList();

            int selectedIndex = _gameLanguages.FindIndex(l =>
                (l.Code == null && currentLanguage == null) ||
                string.Equals(l.Code, currentLanguage, StringComparison.OrdinalIgnoreCase));

            GameLanguageComboBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        }

        private void ShowVersion()
        {
            if (AboutVersionText == null) return;

            string version = FormatVersion(typeof(App).Assembly.GetName().Version);

            AboutVersionText.Text = version == null
                ? "ED Account Switcher"
                : $"ED Account Switcher {version}";
        }

        private static string FormatVersion(Version version)
        {
            if (version == null) return null;
            if (version.Revision > 0) return version.ToString(4);
            if (version.Build > 0) return version.ToString(3);
            return version.ToString(2);
        }

        private double ReadAutoExitDelaySeconds() =>
            Math.Clamp(SettingsStore.GetDouble("AutoExitDelaySeconds", DefaultAutoExitDelaySeconds), 0, 60);

        private void UpdateAutoExitDelayVisibility()
        {
            if (AutoExitDelayPanel == null || AutoExitToggle == null) return;

            AutoExitDelayPanel.IsVisible = AutoExitToggle.IsChecked == true;
        }

        // ---------- handlers ----------

        private void GameLanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;

            if (GameLanguageComboBox.SelectedIndex >= 0 &&
                GameLanguageComboBox.SelectedIndex < _gameLanguages.Count)
            {
                string newLanguage = _gameLanguages[GameLanguageComboBox.SelectedIndex].Code;
                SetSetting("GameLanguage", newLanguage ?? string.Empty);
                MinEdLauncherSettings.SetLanguage(newLanguage);
            }
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            SoundHelper.PlayClick();

            if (LanguageComboBox.SelectedItem is not ComboBoxItem selectedItem) return;

            AppLanguage language = L.Parse(selectedItem.Tag?.ToString());
            if (language == L.Selected) return;

            SetSetting("AppLanguage", L.ToSettingValue(language));
            L.Apply(language);
        }

        private void ThemeRadio_IsCheckedChanged(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            if (sender is RadioButton selectedRadio && selectedRadio.IsChecked == true && selectedRadio.Tag != null)
            {
                SoundHelper.PlayClick();
                string theme = selectedRadio.Tag.ToString();
                SetSetting("AppTheme", theme);
                App.ApplyTheme(theme);
            }
        }

        private void SoundToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            SoundHelper.PlayClick();
            SetSetting("UiSounds", SoundToggle.IsChecked == true);
        }

        private void AutoExitToggle_Toggled(object sender, RoutedEventArgs e)
        {
            UpdateAutoExitDelayVisibility();

            if (_isInitializing) return;
            SoundHelper.PlayClick();
            SetSetting("AutoExit", AutoExitToggle.IsChecked == true);
        }

        private void AutoExitDelayBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_isInitializing) return;

            double seconds = double.IsNaN(args.NewValue) ? DefaultAutoExitDelaySeconds : args.NewValue;
            seconds = Math.Clamp(seconds, 0, 60);

            if (double.IsNaN(args.NewValue))
                sender.Value = seconds;

            SetSetting("AutoExitDelaySeconds", seconds);
        }

        private void HideEmailToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            SoundHelper.PlayClick();
            SetSetting("HideEmails", HideEmailToggle.IsChecked == true);
        }

        private void ShowLocFixLogsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            SoundHelper.PlayClick();
            SetSetting("ShowLocFixLogs", ShowLocFixLogsToggle.IsChecked == true);
        }

        private void PlaceholderToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            SoundHelper.PlayClick();
            SetSetting("PlaceholderEnabled", PlaceholderToggle.IsChecked == true);
        }

        private DispatcherTimer _saveSuccessTimer;

        private void ShowSaveSuccess()
        {
            if (SaveSuccessBar == null) return;

            SaveSuccessBar.IsVisible = true;
            SaveSuccessBar.IsOpen = true;

            _saveSuccessTimer?.Stop();
            _saveSuccessTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _saveSuccessTimer.Tick += (s, e) =>
            {
                _saveSuccessTimer?.Stop();
                if (SaveSuccessBar != null)
                {
                    SaveSuccessBar.IsOpen = false;
                    SaveSuccessBar.IsVisible = false;
                }
            };
            _saveSuccessTimer.Start();
        }

        private void HideSaveSuccess()
        {
            _saveSuccessTimer?.Stop();
            if (SaveSuccessBar != null && SaveSuccessBar.IsOpen)
            {
                SaveSuccessBar.IsOpen = false;
                SaveSuccessBar.IsVisible = false;
            }
        }

        private void InstallPathBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            string path = InstallPathBox.Text ?? "";
            if (ValidateInstallPath(path))
            {
                SaveInstallPath(path);
            }
            else
            {
                HideSaveSuccess();
            }
        }

        private bool ValidateInstallPath(string path)
        {
            bool isValid = GameLocator.IsValidInstallDir(path);

            if (PathErrorBar != null)
            {
                if (isValid)
                {
                    PathErrorBar.IsOpen = false;
                    PathErrorBar.IsVisible = false;
                }
                else
                {
                    PathErrorBar.Title = L.Get("Settings_InvalidPathTitle");
                    PathErrorBar.Message = L.Get("Settings_InvalidPathMessage");
                    PathErrorBar.IsVisible = true;
                    PathErrorBar.IsOpen = true;
                }
            }

            return isValid;
        }

        private void SaveInstallPath(string path)
        {
            string current = SettingsStore.GetString("EdInstallPath", null);
            if (string.Equals(current, path, StringComparison.OrdinalIgnoreCase))
                return;

            bool saved = SettingsStore.Set("EdInstallPath", path);

            if (saved)
            {
                if (SaveErrorBar != null)
                {
                    SaveErrorBar.IsOpen = false;
                    SaveErrorBar.IsVisible = false;
                }
                ShowSaveSuccess();
                LoadGameLanguage();
            }
            else
            {
                HideSaveSuccess();
                ShowSaveError();
            }
        }

        private void AutoDetectInstallPath_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            string detected = GameLocator.FindInstallDir();
            if (!string.IsNullOrEmpty(detected))
            {
                bool sameText = string.Equals(InstallPathBox.Text, detected, StringComparison.OrdinalIgnoreCase);
                InstallPathBox.Text = detected;
                if (sameText && ValidateInstallPath(detected))
                    SaveInstallPath(detected);
            }
            else if (PathErrorBar != null)
            {
                HideSaveSuccess();
                PathErrorBar.Title = L.Get("Settings_InvalidPathTitle");
                PathErrorBar.Message = L.Get("Settings_AutoDetectNotFound");
                PathErrorBar.IsVisible = true;
                PathErrorBar.IsOpen = true;
            }
        }

        private async void BrowseInstallPath_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storageProvider == null) return;

            var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                AllowMultiple = false
            });

            if (folders != null && folders.Count > 0)
            {
                string localPath = folders[0].TryGetLocalPath();
                if (!string.IsNullOrEmpty(localPath))
                    InstallPathBox.Text = localPath;
            }
        }

        // ---------- updates ----------

        private void InitUpdateCard()
        {
            if (UpdateVersionText != null)
                UpdateVersionText.Text = UpdateService.CurrentTag;
        }

        private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            CheckUpdatesButton.IsEnabled = false;
            SetUpdateStatus(null, L.Get("Update_Checking"));

            var result = await UpdateDialog.CheckAsync(App.MainWindowInstance, manual: true);

            switch (result.State)
            {
                case UpdateCheckState.UpToDate:
                    SetUpdateStatus(UpdateOkIcon, L.Get("Update_StatusUpToDate"));
                    ShowUpdateBanner(InfoBarSeverity.Success, L.Get("Update_UpToDate"), null);
                    break;

                case UpdateCheckState.Available:
                    SetUpdateStatus(UpdateAvailableIcon, L.Get("Update_StatusAvailable"));
                    ShowUpdateBanner(InfoBarSeverity.Informational,
                        L.Format("Update_BannerAvailable", result.Info.Tag), null);
                    break;

                default:
                    SetUpdateStatus(UpdateFailedIcon, L.Get("Update_StatusFailed"));
                    ShowUpdateBanner(InfoBarSeverity.Error, L.Get("Update_Failed"), result.Error);
                    break;
            }

            CheckUpdatesButton.IsEnabled = true;
        }

        private void SetUpdateStatus(FontIcon icon, string text)
        {
            UpdateOkIcon.IsVisible = false;
            UpdateAvailableIcon.IsVisible = false;
            UpdateFailedIcon.IsVisible = false;

            if (icon != null)
                icon.IsVisible = true;

            UpdateStatusText.Foreground = icon != null ? icon.Foreground : UpdateVersionText.Foreground;
            UpdateStatusText.Text = text;
        }

        private void ShowUpdateBanner(InfoBarSeverity severity, string title, string message)
        {
            UpdateInfoBar.Severity = severity;
            UpdateInfoBar.Title = title;
            UpdateInfoBar.Message = message ?? "";
            UpdateInfoBar.IsVisible = true;
            UpdateInfoBar.IsOpen = true;

            Dispatcher.UIThread.Post(ScrollUpdateBarIntoView, DispatcherPriority.Background);
        }

        private void ScrollUpdateBarIntoView()
        {
            MainScrollViewer?.ScrollToEnd();
        }
    }
}
