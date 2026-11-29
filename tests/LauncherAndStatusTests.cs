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
        ""path""        ""D:\\Progs\\Steam""
    }
}";
            var paths = GameLocator.ParseSteamLibraryFoldersVdf(vdf);
            Assert.Equal(2, paths.Count);
            Assert.Equal(@"C:\Program Files (x86)\Steam", paths[0]);
            Assert.Equal(@"D:\Progs\Steam", paths[1]);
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
    }
}
