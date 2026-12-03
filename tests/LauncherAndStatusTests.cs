using System;
using EDAccountSwitcher.Core;
using Xunit;

namespace EDSwitcher.Tests
{
    public sealed class LauncherAndStatusTests
    {
        [Theory]
        [InlineData("{\"status\":\"Good\",\"message\":\"\",\"code\":1}", ServerHealth.Online)]
        [InlineData("{\"status\":\"Offline\",\"message\":\"Maintenance\",\"code\":0}", ServerHealth.Offline)]
        [InlineData("{\"status\":\"Issues detected\",\"message\":\"Slow login\",\"code\":2}", ServerHealth.Issues)]
        [InlineData("not-json", ServerHealth.Unknown)]
        public void ServerStatusService_parses_frontier_status(string json, ServerHealth expected)
        {
            var info = ServerStatusService.Parse(json);
            Assert.Equal(expected, info.Health);
        }

        [Fact]
        public void GameLocator_parses_steam_libraryfolders_vdf()
        {
            const string vdf = @"
""libraryfolders""
{
    ""0""
    {
        ""path""        ""C:\\Program Files (x86)\\Steam""
    }
    ""1""
    {
        ""path""        ""D:\\Games\\Steam""
    }
}";
            var paths = GameLocator.ParseSteamLibraryFoldersVdf(vdf);
            Assert.Equal(2, paths.Count);
            Assert.Equal(@"C:\Program Files (x86)\Steam", paths[0]);
            Assert.Equal(@"D:\Games\Steam", paths[1]);
        }

        [Fact]
        public void GameLauncher_builds_expected_frontier_arguments()
        {
            var product = new AuthorizedProductInfo(
                Name: "Elite Dangerous: Odyssey",
                Sku: "FORC-FDEV-DO-1000",
                DirectoryName: "elite-dangerous-odyssey-64",
                Filter: "edo",
                GameArgs: "/edo",
                ServerArgs: "/live",
                SortKey: 0,
                TestApi: false);

            string args = GameLauncher.BuildLaunchArguments(
                authToken: "AUTH123",
                machineToken: "MACH456",
                isOnline: true,
                vrMode: true,
                gameLanguage: "ru",
                product: product);

            Assert.Equal("\"ServerToken MACH456 AUTH123 /live\" /language ru /vr /edo", args);
        }

        [Fact]
        public void GameLauncher_builds_novr_without_language_when_default()
        {
            string args = GameLauncher.BuildLaunchArguments(
                authToken: "AUTH123",
                machineToken: "MACH456",
                isOnline: true,
                vrMode: false,
                gameLanguage: null,
                product: null);

            Assert.Equal("\"ServerToken MACH456 AUTH123\" /novr", args);
        }

        [Fact]
        public void GameLauncher_matches_product_by_filter()
        {
            var authorized = new[]
            {
                new AuthorizedProductInfo("Odyssey", "FORC-FDEV-DO-1000", "elite-dangerous-odyssey-64", "edo", "", "", 0, false),
                new AuthorizedProductInfo("Horizons", "FORC-FDEV-D-1013", "elite-dangerous-64", "edh", "", "", 1, false)
            };

            var installed = new InstalledProduct("Elite Dangerous: Odyssey (Live)", "elite-dangerous-odyssey-64", new Version(4, 0), "EliteDangerous64.exe", "edo");
            var matched = GameLauncher.MatchAuthorizedProduct(authorized, installed, @"C:\ED\Products");

            Assert.NotNull(matched);
            Assert.Equal("FORC-FDEV-DO-1000", matched.Sku);
        }

        [Fact]
        public void LocFixConfig_round_trips_all_ini_fields()
        {
            var original = new LocFixConfig
            {
                EnableLoc = false,
                EnableRaw = true,
                AutoRuOnly = false,
                UiFovFix = true,
                UiFovCurve = 0.275,
                UiLangEn = true,
                CustomFonts = true,
                DisableFontFix = true,
                OverlayLang = 2,
                DebugDump = true,
                OverlayX = 48,
                OverlayY = 96,
                HotkeyVk = 0x77 // F8
            };

            string ini = original.Serialize();
            var parsed = LocFixConfig.Parse(ini);

            Assert.Equal(LocFixConfig.CurrentConfigVersion, parsed.ConfigVersion);
            Assert.Equal(original.EnableLoc, parsed.EnableLoc);
            Assert.Equal(original.EnableRaw, parsed.EnableRaw);
            Assert.Equal(original.AutoRuOnly, parsed.AutoRuOnly);
            Assert.Equal(original.UiFovFix, parsed.UiFovFix);
            Assert.Equal(original.UiFovCurve, parsed.UiFovCurve, 3);
            Assert.Equal(original.UiLangEn, parsed.UiLangEn);
            Assert.Equal(original.CustomFonts, parsed.CustomFonts);
            Assert.Equal(original.DisableFontFix, parsed.DisableFontFix);
            Assert.Equal(original.OverlayLang, parsed.OverlayLang);
            Assert.Equal(original.DebugDump, parsed.DebugDump);
            Assert.Equal(original.OverlayX, parsed.OverlayX);
            Assert.Equal(original.OverlayY, parsed.OverlayY);
            Assert.Equal(original.HotkeyVk, parsed.HotkeyVk);
        }

        [Fact]
        public void LocFixConfig_computes_corner_presets_for_1080p()
        {
            Assert.Equal((16, 16), LocFixConfig.ComputeCornerPreset("TopLeft", 1920, 1080));
            Assert.Equal((1920 - 296 - 16, 16), LocFixConfig.ComputeCornerPreset("TopRight", 1920, 1080));
            Assert.Equal((16, 1080 - 340 - 16), LocFixConfig.ComputeCornerPreset("BottomLeft", 1920, 1080));
            Assert.Equal((1920 - 296 - 16, 1080 - 340 - 16), LocFixConfig.ComputeCornerPreset("BottomRight", 1920, 1080));
        }

        [Fact]
        public void GameLanguage_always_offers_system_default_and_english()
        {
            var langs = GameLanguage.GetAvailableLanguages("");
            Assert.True(langs.Count >= 2);
            Assert.Null(langs[0].Code);
            Assert.Equal("en", langs[1].Code);
            Assert.Equal("English", langs[1].DisplayName);
        }

        [Fact]
        public void LocFixUpdater_parses_release_tags()
        {
            Assert.True(LocFixUpdater.TryParseVersion("v1.0.0", out var v1));
            Assert.Equal(new Version(1, 0, 0), v1);
            Assert.True(LocFixUpdater.TryParseVersion("v1.2-beta", out var v2));
            Assert.Equal(new Version(1, 2, 0), v2);
        }

        [Fact]
        public void LocFixConfig_parses_string_overlay_lang_and_ignores_out_of_range()
        {
            const string ini = "overlay_lang=en\nui_fov_curve=9.9\nhotkey_vk=999\n";
            var parsed = LocFixConfig.Parse(ini);

            Assert.Equal(2, parsed.OverlayLang);
            Assert.Equal(0.15, parsed.UiFovCurve, 3);
            Assert.Equal(117, parsed.HotkeyVk);
        }

        [Fact]
        public void LocFixConfig_persists_plugin_enabled_states()
        {
            var cfg = new LocFixConfig();
            cfg.SetPluginEnabled("plugin_alpha", true);
            cfg.SetPluginEnabled("plugin_beta", false);

            string ini = cfg.Serialize();
            Assert.Contains("plugin_plugin_alpha=1", ini);
            Assert.Contains("plugin_plugin_beta=0", ini);

            var parsed = LocFixConfig.Parse(ini);
            Assert.True(parsed.GetPluginEnabled("plugin_alpha", defaultEnabled: false));
            Assert.False(parsed.GetPluginEnabled("plugin_beta", defaultEnabled: true));
            Assert.True(parsed.GetPluginEnabled("unknown_plugin", defaultEnabled: true));
        }

        [Fact]
        public void PluginManager_collects_subfolders_before_direct_dlls_and_ignores_nested()
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "edplug-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                string plugins = System.IO.Path.Combine(tmp, "plugins");
                string subB = System.IO.Path.Combine(plugins, "b_mod");
                string subA = System.IO.Path.Combine(plugins, "a_mod");
                string nested = System.IO.Path.Combine(subA, "too_deep");
                System.IO.Directory.CreateDirectory(subB);
                System.IO.Directory.CreateDirectory(nested);

                System.IO.File.WriteAllText(System.IO.Path.Combine(plugins, "z_direct.dll"), "");
                System.IO.File.WriteAllText(System.IO.Path.Combine(subB, "b.dll"), "");
                System.IO.File.WriteAllText(System.IO.Path.Combine(subA, "a.dll"), "");
                System.IO.File.WriteAllText(System.IO.Path.Combine(nested, "ignored.dll"), "");

                var candidates = PluginManager.CollectCandidateDlls(tmp);
                Assert.Equal(3, candidates.Count);
                Assert.EndsWith(@"a_mod\a.dll", candidates[0].RelativePath);
                Assert.True(candidates[0].IsIsolated);
                Assert.EndsWith(@"b_mod\b.dll", candidates[1].RelativePath);
                Assert.True(candidates[1].IsIsolated);
                Assert.EndsWith(@"plugins\z_direct.dll", candidates[2].RelativePath);
                Assert.False(candidates[2].IsIsolated);
            }
            finally
            {
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
        }

        [Fact]
        public void PluginManager_SetPluginEnabled_renames_folder_to_disabled_and_back()
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "edplug-disable-" + Guid.NewGuid().ToString("N"));
            try
            {
                string pluginDir = System.IO.Path.Combine(tmp, "plugins", "my_mod");
                System.IO.Directory.CreateDirectory(pluginDir);
                string dllPath = System.IO.Path.Combine(pluginDir, "ed_plugin_my_mod.dll");
                string iniPath = System.IO.Path.Combine(pluginDir, "ed_my_mod.ini");
                System.IO.File.WriteAllText(dllPath, "stub");
                System.IO.File.WriteAllText(iniPath, "[my_mod]\nflag=1\n");

                var plugin = new DiscoveredPlugin
                {
                    Id = "my_mod",
                    NameRu = "Тест",
                    NameEn = "Test",
                    Version = "1.0.0",
                    IsEnabled = true,
                    DllPath = dllPath,
                    RelativePath = @"plugins\my_mod\ed_plugin_my_mod.dll",
                    PluginDirectory = pluginDir,
                    IniPath = iniPath,
                    IsIsolatedFolder = true
                };

                Assert.True(PluginManager.SetPluginEnabled(tmp, plugin, false, out string err1), err1);
                Assert.False(plugin.IsEnabled);
                Assert.True(plugin.IsDisabledFolder);
                Assert.True(System.IO.Directory.Exists(System.IO.Path.Combine(tmp, "plugins", "my_mod.disabled")));
                Assert.False(System.IO.Directory.Exists(pluginDir));
                Assert.EndsWith(@"plugins\my_mod.disabled\ed_plugin_my_mod.dll", plugin.RelativePath);
                Assert.True(System.IO.File.Exists(plugin.IniPath));
                Assert.False(LocFixConfig.LoadFromDirectory(tmp).GetPluginEnabled("my_mod", true));

                Assert.True(PluginManager.SetPluginEnabled(tmp, plugin, true, out string err2), err2);
                Assert.True(plugin.IsEnabled);
                Assert.False(plugin.IsDisabledFolder);
                Assert.True(System.IO.Directory.Exists(pluginDir));
                Assert.False(System.IO.Directory.Exists(System.IO.Path.Combine(tmp, "plugins", "my_mod.disabled")));
                Assert.EndsWith(@"plugins\my_mod\ed_plugin_my_mod.dll", plugin.RelativePath);
                Assert.True(LocFixConfig.LoadFromDirectory(tmp).GetPluginEnabled("my_mod", false));
            }
            finally
            {
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
        }

        [Fact]
        public void LocFixConfig_roundtrips_plugin_hotkeys_and_ignores_invalid_vk()
        {
            string raw =
                "config_version=1\n" +
                "plugin_plugin_alpha=1\n" +
                "hotkey_plugin_plugin_alpha=118\n" +
                "hotkey_plugin_plugin_beta=45\n" +
                "hotkey_plugin_bad=2\n";

            var parsed = LocFixConfig.Parse(raw);
            Assert.Equal(118, parsed.GetPluginHotkey("plugin_alpha"));
            Assert.Equal(45, parsed.GetPluginHotkey("plugin_beta"));
            Assert.Null(parsed.GetPluginHotkey("bad"));

            parsed.SetPluginHotkey("plugin_beta", null);
            parsed.SetPluginHotkey("plugin_gamma", 119);

            string serialized = parsed.Serialize();
            Assert.Contains("hotkey_plugin_plugin_alpha=118\n", serialized);
            Assert.Contains("hotkey_plugin_plugin_gamma=119\n", serialized);
            Assert.DoesNotContain("hotkey_plugin_plugin_beta", serialized);

            var reparsed = LocFixConfig.Parse(serialized);
            Assert.Equal(118, reparsed.GetPluginHotkey("plugin_alpha"));
            Assert.Equal(119, reparsed.GetPluginHotkey("plugin_gamma"));
            Assert.Null(reparsed.GetPluginHotkey("plugin_beta"));
        }
    }
}
