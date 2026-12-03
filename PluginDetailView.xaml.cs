using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using EDAccountSwitcher.Core;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class PluginDetailView : UserControl
    {
        private readonly DiscoveredPlugin _plugin;
        private readonly string _productDir;
        private readonly Action _onBack;
        private readonly Action<string> _onDeleted;
        private bool _isLoading = true;
        private bool _isCapturingHotkey;
        private TopLevel _attachedTopLevel;

        public PluginDetailView()
        {
            InitializeComponent();
        }

        public PluginDetailView(
            DiscoveredPlugin plugin,
            string productDir,
            Action onBack,
            Action<string> onDeleted)
        {
            InitializeComponent();
            _plugin = plugin;
            _productDir = productDir;
            _onBack = onBack;
            _onDeleted = onDeleted;

            ToolTip.SetTip(ReloadIniButton, L.Get("Plugins_RefreshTooltip"));
            ToolTip.SetTip(ClearHotkeyButton, L.Get("Plugins_HotkeyClearTooltip"));
            Loaded += (_, _) => LoadDynamicOptions();
            Unloaded += (_, _) => StopHotkeyCapture();
            PopulateUi();
        }

        private void PopulateUi()
        {
            _isLoading = true;
            bool preferRussian = L.ActiveLanguageTag is "ru" or "be";
            string displayName = preferRussian ? _plugin.NameRu : _plugin.NameEn;
            string description = preferRussian ? _plugin.DescRu : _plugin.DescEn;
            string altName = preferRussian ? _plugin.NameEn : _plugin.NameRu;

            PluginTitleText.Text = displayName;
            PluginVersionText.Text = "v" + _plugin.Version.TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(description))
                PluginSubtitleText.Text = description;
            else
                PluginSubtitleText.Text = !string.Equals(displayName, altName, StringComparison.OrdinalIgnoreCase)
                    ? altName
                    : _plugin.RelativePath;

            DetailIdText.Text = _plugin.Id;
            DetailPathText.Text = _plugin.RelativePath;
            DetailHooksText.Text = _plugin.HooksTotal > 0 ? _plugin.HooksTotal.ToString() : "0";

            EnabledToggle.IsChecked = _plugin.IsEnabled;

            if (_plugin.HasGameVersionMismatch)
            {
                VersionMismatchBar.Title = L.Get("Plugins_VersionMismatchTitle");
                VersionMismatchBar.Message = L.Format("Plugins_VersionMismatchDesc", _plugin.TargetGameVersion, _plugin.GameExeVersion);
                VersionMismatchBar.IsVisible = true;
                VersionMismatchBar.IsOpen = true;
            }
            else
            {
                VersionMismatchBar.IsOpen = false;
                VersionMismatchBar.IsVisible = false;
            }

            UpdateHotkeyUi();
            UpdateLogButton();
            LoadIniEditor();
            _isLoading = false;
        }

        private void UpdateLogButton()
        {
            OpenLogButton.IsVisible = !string.IsNullOrEmpty(_plugin.LogPath) && File.Exists(_plugin.LogPath);
        }

        private void UpdateHotkeyUi()
        {
            if (_isCapturingHotkey)
            {
                HotkeyBindButton.Content = L.Get("LocFix_HotkeyPressPrompt");
                HotkeyBindButton.Classes.Add("accent");
                ClearHotkeyButton.IsVisible = false;
            }
            else if (_plugin.HotkeyVk.HasValue)
            {
                HotkeyBindButton.Content = LocFixConfig.FormatVirtualKey(_plugin.HotkeyVk.Value);
                HotkeyBindButton.Classes.Remove("accent");
                ClearHotkeyButton.IsVisible = true;
            }
            else
            {
                HotkeyBindButton.Content = L.Get("Plugins_HotkeyNone");
                HotkeyBindButton.Classes.Remove("accent");
                ClearHotkeyButton.IsVisible = false;
            }
        }

        private void HotkeyBindButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (_isCapturingHotkey)
            {
                StopHotkeyCapture();
                return;
            }

            _attachedTopLevel = TopLevel.GetTopLevel(this);
            if (_attachedTopLevel == null)
                return;

            _isCapturingHotkey = true;
            UpdateHotkeyUi();
            _attachedTopLevel.AddHandler(InputElement.KeyDownEvent, OnCaptureKeyDown, RoutingStrategies.Tunnel);
        }

        private void StopHotkeyCapture()
        {
            if (_attachedTopLevel != null)
            {
                _attachedTopLevel.RemoveHandler(InputElement.KeyDownEvent, OnCaptureKeyDown);
                _attachedTopLevel = null;
            }

            if (_isCapturingHotkey)
            {
                _isCapturingHotkey = false;
                UpdateHotkeyUi();
            }
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (!_isCapturingHotkey)
                return;

            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                StopHotkeyCapture();
                return;
            }

            int vk = LocFixPage.KeyToVirtualKey(e.Key);
            if (vk < 8 || vk > 254)
                return;

            SavePluginHotkey(vk);
            StopHotkeyCapture();
        }

        private void ClearHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            SavePluginHotkey(null);
        }

        private void SavePluginHotkey(int? vk)
        {
            _plugin.HotkeyVk = vk;
            UpdateHotkeyUi();

            var config = LocFixConfig.LoadFromDirectory(_productDir);
            config.SetPluginHotkey(_plugin.Id, vk);
            if (!LocFixConfig.SaveToDirectory(_productDir, config, out string error))
                ShowBanner(InfoBarSeverity.Error, L.Get("Settings_SaveFailedTitle"), error);
        }

        private void OpenLogButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (string.IsNullOrEmpty(_plugin.LogPath) || !File.Exists(_plugin.LogPath))
                return;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _plugin.LogPath,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void LoadDynamicOptions()
        {
            var options = PluginManager.ReadPluginOptions(_plugin.DllPath);
            RenderDynamicOptions(options);
        }

        private void RenderDynamicOptions(IReadOnlyList<PluginOptionInfo> options)
        {
            OptionsListHost.Children.Clear();
            if (options == null || options.Count == 0)
            {
                OptionsSectionPanel.IsVisible = false;
                return;
            }

            OptionsSectionPanel.IsVisible = true;
            bool preferRussian = L.ActiveLanguageTag is "ru" or "be";
            string onLabel = L.Get("Settings_On");
            string offLabel = L.Get("Settings_Off");
            string saveLabel = L.Get("Plugins_IniSave");
            string runLabel = L.Get("Plugins_OptionRun");

            FontFamily symbolFont = null;
            if (this.TryFindResource("SymbolThemeFontFamily", ActualThemeVariant, out object sfObj) && sfObj is FontFamily sf)
                symbolFont = sf;
            else if (Application.Current?.TryFindResource("SymbolThemeFontFamily", ActualThemeVariant, out object sfApp) == true && sfApp is FontFamily sfa)
                symbolFont = sfa;

            for (int i = 0; i < options.Count; i++)
            {
                var opt = options[i];
                if (i > 0)
                {
                    var divider = new Border
                    {
                        Height = 1,
                        Margin = new Thickness(-16, 0, -16, 0)
                    };
                    divider.Bind(Border.BackgroundProperty, this.GetResourceObservable("CardStrokeColorDefaultBrush"));
                    OptionsListHost.Children.Add(divider);
                }

                string label = preferRussian ? opt.LabelRu : opt.LabelEn;
                string value = preferRussian ? opt.ValueRu : opt.ValueEn;

                var labelBlock = new TextBlock
                {
                    Text = label,
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 16, 0)
                };

                Control rightControl;
                switch (opt.Type)
                {
                    case PluginOptionType.Bool:
                    {
                        bool initialVal = opt.BoolValue;
                        var toggle = new ToggleSwitch
                        {
                            IsChecked = initialVal,
                            OnContent = onLabel,
                            OffContent = offLabel,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        int optIdx = opt.Index;
                        toggle.IsCheckedChanged += (s, _) =>
                        {
                            if (s is ToggleSwitch ts && (ts.IsChecked == true) == initialVal)
                                return;

                            SoundHelper.PlayClick();
                            var updated = PluginManager.StepPluginOption(_plugin.DllPath, optIdx, 0);
                            RenderDynamicOptions(updated);
                            LoadIniEditor();
                        };
                        rightControl = toggle;
                        break;
                    }

                    case PluginOptionType.Choice:
                    {
                        int optIdx = opt.Index;
                        var prevBtn = new Button
                        {
                            Padding = new Thickness(8, 6),
                            VerticalAlignment = VerticalAlignment.Center,
                            Content = new FontIcon
                            {
                                Glyph = "\uE76B",
                                FontFamily = symbolFont,
                                FontSize = 11
                            }
                        };
                        prevBtn.Click += (_, _) =>
                        {
                            SoundHelper.PlayClick();
                            var updated = PluginManager.StepPluginOption(_plugin.DllPath, optIdx, -1);
                            RenderDynamicOptions(updated);
                            LoadIniEditor();
                        };

                        var valPill = new Border
                        {
                            Padding = new Thickness(12, 5),
                            CornerRadius = new CornerRadius(6),
                            BorderThickness = new Thickness(1),
                            MinWidth = 96,
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = value,
                                FontSize = 13,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        };
                        valPill.Bind(Border.BackgroundProperty, this.GetResourceObservable("LayerFillColorDefaultBrush"));
                        valPill.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CardStrokeColorDefaultBrush"));

                        var nextBtn = new Button
                        {
                            Padding = new Thickness(8, 6),
                            VerticalAlignment = VerticalAlignment.Center,
                            Content = new FontIcon
                            {
                                Glyph = "\uE76C",
                                FontFamily = symbolFont,
                                FontSize = 11
                            }
                        };
                        nextBtn.Click += (_, _) =>
                        {
                            SoundHelper.PlayClick();
                            var updated = PluginManager.StepPluginOption(_plugin.DllPath, optIdx, +1);
                            RenderDynamicOptions(updated);
                            LoadIniEditor();
                        };

                        var choicePanel = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 6,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        choicePanel.Children.Add(prevBtn);
                        choicePanel.Children.Add(valPill);
                        choicePanel.Children.Add(nextBtn);
                        rightControl = choicePanel;
                        break;
                    }

                    case PluginOptionType.Text:
                    {
                        int optIdx = opt.Index;
                        var textBox = new TextBox
                        {
                            Text = value,
                            MinWidth = 180,
                            MaxWidth = 260,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        var saveBtn = new Button
                        {
                            Content = saveLabel,
                            Padding = new Thickness(12, 6),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        saveBtn.Classes.Add("accent");
                        saveBtn.Click += (_, _) =>
                        {
                            SoundHelper.PlayClick();
                            var updated = PluginManager.SetPluginOptionText(_plugin.DllPath, optIdx, textBox.Text ?? string.Empty);
                            RenderDynamicOptions(updated);
                            LoadIniEditor();
                        };

                        var textPanel = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 6,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        textPanel.Children.Add(textBox);
                        textPanel.Children.Add(saveBtn);
                        rightControl = textPanel;
                        break;
                    }

                    default: // PluginOptionType.Action
                    {
                        int optIdx = opt.Index;
                        var actionBtn = new Button
                        {
                            Content = string.IsNullOrWhiteSpace(value) ? runLabel : value,
                            Padding = new Thickness(14, 6),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        actionBtn.Click += (_, _) =>
                        {
                            SoundHelper.PlayClick();
                            var updated = PluginManager.StepPluginOption(_plugin.DllPath, optIdx, 0);
                            RenderDynamicOptions(updated);
                            LoadIniEditor();
                        };
                        rightControl = actionBtn;
                        break;
                    }
                }

                var rowGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    IsEnabled = !opt.Dimmed,
                    Opacity = opt.Dimmed ? 0.5 : 1.0
                };
                Grid.SetColumn(labelBlock, 0);
                Grid.SetColumn(rightControl, 1);
                rowGrid.Children.Add(labelBlock);
                rowGrid.Children.Add(rightControl);

                OptionsListHost.Children.Add(rowGrid);
            }
        }

        private void LoadIniEditor()
        {
            bool hasIni = !string.IsNullOrEmpty(_plugin.IniPath) && File.Exists(_plugin.IniPath);
            IniSectionPanel.IsVisible = hasIni;
            if (!hasIni)
                return;

            string iniFileName = Path.GetFileName(_plugin.IniPath);
            IniHeaderText.Text = iniFileName;
            IniStatusText.Text = _plugin.IniPath;
            IniEditorTextBox.Text = PluginManager.ReadPluginIni(_plugin);
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            StopHotkeyCapture();
            _onBack?.Invoke();
        }

        private void EnabledToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SoundHelper.PlayClick();

            bool newEnabled = EnabledToggle.IsChecked == true;
            if (!PluginManager.SetPluginEnabled(_productDir, _plugin, newEnabled, out string error))
            {
                _isLoading = true;
                EnabledToggle.IsChecked = !newEnabled;
                _isLoading = false;
                ShowBanner(InfoBarSeverity.Error, L.Get("Settings_SaveFailedTitle"), error);
                return;
            }

            DetailPathText.Text = _plugin.RelativePath;
            UpdateLogButton();
            LoadDynamicOptions();
            LoadIniEditor();
        }

        private void ReloadIniButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            LoadIniEditor();
            LoadDynamicOptions();
        }

        private void SaveIniButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            try
            {
                PluginManager.WritePluginIni(_plugin, IniEditorTextBox.Text ?? string.Empty);
                string fileName = Path.GetFileName(_plugin.IniPath);
                IniStatusText.Text = _plugin.IniPath;
                LoadDynamicOptions();
                ShowBanner(InfoBarSeverity.Success, L.Format("Plugins_IniSaved", fileName), null);
            }
            catch (Exception ex)
            {
                ShowBanner(InfoBarSeverity.Error, L.Get("Settings_SaveFailedTitle"), ex.Message);
            }
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();
            if (!Directory.Exists(_plugin.PluginDirectory))
                return;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _plugin.PluginDirectory,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private async void DeletePluginButton_Click(object sender, RoutedEventArgs e)
        {
            SoundHelper.PlayClick();

            bool preferRussian = L.ActiveLanguageTag is "ru" or "be";
            string name = preferRussian ? _plugin.NameRu : _plugin.NameEn;

            var dialog = new ContentDialog
            {
                Title = L.Get("Plugins_DeleteTitle"),
                Content = L.Format("Plugins_DeleteConfirm", name, _plugin.Id),
                PrimaryButtonText = L.Get("Common_Delete"),
                CloseButtonText = L.Get("Common_Cancel")
            };

            var result = await dialog.ShowAsync(App.MainWindowInstance);
            if (result != ContentDialogResult.Primary)
                return;

            try
            {
                PluginManager.UninstallPlugin(_plugin);

                var config = LocFixConfig.LoadFromDirectory(_productDir);
                bool changed = config.PluginStates.Remove(_plugin.Id);
                changed |= config.PluginHotkeys.Remove(_plugin.Id);
                if (changed)
                    LocFixConfig.SaveToDirectory(_productDir, config, out _);

                _onDeleted?.Invoke(name);
            }
            catch (Exception ex)
            {
                ShowBanner(InfoBarSeverity.Error, L.Get("Plugins_DeleteFailed"), ex.Message);
            }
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
