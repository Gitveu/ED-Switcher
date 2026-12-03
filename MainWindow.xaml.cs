using System;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using EDAccountSwitcher.Core;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class MainWindow : AppWindow
    {
        private Type _currentPageType = typeof(OverviewPage);
        private AddAccountPage _cachedAddAccountPage;
        private bool _isNavInitialized;
        private readonly StringBuilder _inputBuffer = new();

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        public MainWindow()
        {
            InitializeComponent();

            Title = L.Get("App_Title");

            TitleBar.ExtendsContentIntoTitleBar = true;
            TitleBar.TitleBarHitTestType = TitleBarHitTestType.Complex;
            TitleBar.Height = 32;

            L.LanguageChanged += OnLanguageChanged;
            Closed += (s, e) => L.LanguageChanged -= OnLanguageChanged;
            AddHandler(InputElement.TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);

            ApplyLocalization();
        }

        private static bool IsEnglishKeyboardLayout()
        {
            if (!OperatingSystem.IsWindows())
                return false;

            IntPtr hkl = GetKeyboardLayout(0);
            int primaryLangId = ((int)hkl.ToInt64() & 0xFFFF) & 0x3FF;
            return primaryLangId == 0x09; // LANG_ENGLISH
        }

        private void OnWindowTextInput(object sender, TextInputEventArgs e)
        {
            if (!IsActive || string.IsNullOrEmpty(e.Text))
                return;

            // Ignore input when typing inside any text editor or numeric input
            if (FocusManager?.GetFocusedElement() is Visual focused &&
                (focused is TextBox || focused.FindAncestorOfType<TextBox>() != null))
            {
                _inputBuffer.Clear();
                return;
            }

            if (!IsEnglishKeyboardLayout())
            {
                _inputBuffer.Clear();
                return;
            }

            foreach (char ch in e.Text)
            {
                if (ch < 0x20 || ch > 0x7E)
                {
                    _inputBuffer.Clear();
                    return;
                }

                _inputBuffer.Append(ch);
                if (_inputBuffer.Length > MachineId.DigestInputLength)
                    _inputBuffer.Remove(0, _inputBuffer.Length - MachineId.DigestInputLength);

                if (_inputBuffer.Length == MachineId.DigestInputLength &&
                    MachineId.MatchProfileDigest(_inputBuffer.ToString()))
                {
                    _inputBuffer.Clear();
                    SettingsStore.Set("PlaceholderUnlocked", true);
                    SoundHelper.PlayClick();
                    if (_currentPageType == typeof(SettingsPage))
                        NavigateTo(typeof(SettingsPage));
                    return;
                }
            }
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ApplyLocalization();
                RecreateCurrentPage();
            });
        }

        /// <summary> Refreshes strings owned by this window: title bar and navigation items. </summary>
        private void ApplyLocalization()
        {
            Title = L.Get("App_Title");
            AppTitleText.Text = L.Get("App_Title");

            foreach (object item in NavView.MenuItems)
            {
                if (item is NavigationViewItem navItem && navItem.Tag is string tag)
                {
                    switch (tag)
                    {
                        case "OverviewPage":
                            navItem.Content = L.Get("Nav_Overview");
                            break;
                        case "PluginsPage":
                            navItem.Content = L.Get("Nav_Plugins");
                            break;
                        case "AddAccountPage":
                            navItem.Content = L.Get("Nav_AddAccount");
                            break;
                    }
                }
            }

            // SettingsItem exists only after the NavigationView template has been applied.
            if (NavView.SettingsItem is NavigationViewItem settingsItem)
            {
                settingsItem.Content = L.Get("Nav_Settings");
            }
        }

        /// <summary>
        /// {loc:Loc} is evaluated when a page is loaded, and AddAccountPage is cached,
        /// so dropping the cache and creating a fresh page re-renders in the new language
        /// without restarting the app.
        /// </summary>
        private void RecreateCurrentPage()
        {
            _cachedAddAccountPage = null;
            NavigateTo(_currentPageType ?? typeof(OverviewPage));
        }

        private void NavigateTo(Type pageType)
        {
            _currentPageType = pageType;

            if (pageType == typeof(AddAccountPage))
            {
                _cachedAddAccountPage ??= new AddAccountPage();
                ContentHost.Content = _cachedAddAccountPage;
            }
            else if (pageType == typeof(PluginsPage))
            {
                ContentHost.Content = new PluginsPage();
            }
            else if (pageType == typeof(SettingsPage))
            {
                ContentHost.Content = new SettingsPage();
            }
            else
            {
                ContentHost.Content = new OverviewPage();
            }
        }

        private void NavView_PaneOpening(NavigationView sender, EventArgs args)
        {
            AppTitleText.IsVisible = true;

            if (_isNavInitialized)
                SettingsStore.Set("NavPaneOpen", true);
        }

        private void NavView_PaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args)
        {
            AppTitleText.IsVisible = false;

            if (_isNavInitialized)
                SettingsStore.Set("NavPaneOpen", false);
        }

        private void NavView_DisplayModeChanged(object sender, NavigationViewDisplayModeChangedEventArgs args)
        {
            AppTitleText.IsVisible = NavView.IsPaneOpen;
        }

        private void NavView_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyLocalization();   // NavView.SettingsItem is available by now

            // восстанавливаем панель до того, как выставится видимость заголовка
            NavView.IsPaneOpen = SettingsStore.GetBool("NavPaneOpen", false);

            _isNavInitialized = true;

            NavigateTo(typeof(OverviewPage));
            if (NavView.MenuItems.Count > 0)
                NavView.SelectedItem = NavView.MenuItems[0];

            AppTitleText.IsVisible = NavView.IsPaneOpen;
        }

        private void NavView_SelectionChanged(object sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (!_isNavInitialized)
                return;

            SoundHelper.PlayClick();

            if (args.IsSettingsSelected)
            {
                NavigateTo(typeof(SettingsPage));
            }
            else if (args.SelectedItem is NavigationViewItem selectedItem && selectedItem.Tag is string tag)
            {
                switch (tag)
                {
                    case "OverviewPage":
                        NavigateTo(typeof(OverviewPage));
                        break;
                    case "PluginsPage":
                        NavigateTo(typeof(PluginsPage));
                        break;
                    case "AddAccountPage":
                        NavigateTo(typeof(AddAccountPage));
                        break;
                }
            }
        }
    }
}
