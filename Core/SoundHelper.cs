using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;

namespace EDAccountSwitcher.Core
{
    public static class SoundHelper
    {
        private static SoundPlayer _player;
        private static MemoryStream _embeddedStream;

        private static bool? _soundsEnabled;

        static SoundHelper()
        {
            try
            {
                string soundPath = Path.Combine(AppContext.BaseDirectory, "Assets", "click.wav");

                if (File.Exists(soundPath))
                {
                    _player = new SoundPlayer(soundPath);
                    _player.LoadAsync();
                }
                else
                {
                    Assembly assembly = typeof(SoundHelper).Assembly;
                    string resourceName = assembly.GetManifestResourceNames()
                        .FirstOrDefault(n => n.EndsWith(".click.wav", StringComparison.OrdinalIgnoreCase));

                    if (resourceName != null)
                    {
                        using Stream resourceStream = assembly.GetManifestResourceStream(resourceName);
                        if (resourceStream != null)
                        {
                            _embeddedStream = new MemoryStream();
                            resourceStream.CopyTo(_embeddedStream);
                            _embeddedStream.Position = 0;
                            _player = new SoundPlayer(_embeddedStream);
                            _player.LoadAsync();
                        }
                    }
                }
            }
            catch { }

            // The toggle in Settings writes through SettingsStore, so drop the cache when it changes.
            SettingsStore.Changed += keys =>
            {
                if (keys == null || keys.Contains("UiSounds"))
                    _soundsEnabled = null;
            };
        }

        public static bool IsEnabled => (_soundsEnabled ??= SettingsStore.GetBool("UiSounds", true));

        public static void PlayClick()
        {
            try
            {
                if (IsEnabled) _player?.Play();
            }
            catch { }
        }
    }
}
