using System;
using Avalonia;
using EDAccountSwitcher.Updating;

namespace EDAccountSwitcher
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], UpdateService.ApplySwitch, StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = UpdateService.ApplyStagedUpdate(args);
                return;
            }

            UpdateService.CleanupAfterUpdate();
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace();
    }
}
