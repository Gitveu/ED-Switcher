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
    }
}
