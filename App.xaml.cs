using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using EDAccountSwitcher.Core;
using EDAccountSwitcher.Localization;
using EDAccountSwitcher.Updating;

namespace EDAccountSwitcher
{
    public partial class App : Application
    {
        public static MainWindow MainWindowInstance { get; set; }

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            // Must run before any AXAML page is loaded: {loc:Loc} reads the strings at load time.
            LocalizationManager.Initialize(SettingsStore.GetString("AppLanguage", "System"));
            ApplyTheme(SettingsStore.GetString("AppTheme", "Default"));

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                MainWindowInstance = new MainWindow();
                desktop.MainWindow = MainWindowInstance;

                _ = CheckForUpdatesAsync();
            }

            base.OnFrameworkInitializationCompleted();
        }

        public static void ApplyTheme(string theme)
        {
            if (Current == null) return;

            Current.RequestedThemeVariant = theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }

        private static async Task CheckForUpdatesAsync()
        {
            await Task.Delay(4000);   // не мешаем первой отрисовке

            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (MainWindowInstance != null)
                    await UpdateDialog.CheckAsync(MainWindowInstance);
            });
        }
    }
}
