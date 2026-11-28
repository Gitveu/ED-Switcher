using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EDAccountSwitcher.Core
{
    public enum ServerHealth
    {
        Online,
        Issues,
        Offline,
        Unknown
    }

    public sealed record ServerStatusInfo(
        ServerHealth Health,
        string StatusText,
        string Message,
        int? Code);

    public static class ServerStatusService
    {
        public const string EndpointUrl = "https://ed-server-status.orerve.net/";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("EDAccountSwitcher/1.7");
            return client;
        }

        public static async Task<ServerStatusInfo> FetchAsync(CancellationToken ct = default)
        {
            try
            {
                using var response = await Http.GetAsync(EndpointUrl, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return new ServerStatusInfo(ServerHealth.Unknown, "Unknown", $"HTTP {(int)response.StatusCode}", null);

                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return Parse(json);
            }
            catch (Exception ex)
            {
                return new ServerStatusInfo(ServerHealth.Unknown, "Unknown", ex.Message, null);
            }
        }

        public static ServerStatusInfo Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ServerStatusInfo(ServerHealth.Unknown, "Unknown", string.Empty, null);

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string status = root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
                    ? s.GetString() ?? string.Empty
                    : string.Empty;

                string message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString() ?? string.Empty
                    : string.Empty;

                int? code = root.TryGetProperty("code", out var c) && c.TryGetInt32(out var codeVal)
                    ? codeVal
                    : null;

                ServerHealth health = Classify(status, code);
                return new ServerStatusInfo(health, status, message, code);
            }
            catch (JsonException ex)
            {
                return new ServerStatusInfo(ServerHealth.Unknown, "Unknown", ex.Message, null);
            }
        }

        public static ServerHealth Classify(string status, int? code)
        {
            if (code == 1 || string.Equals(status, "Good", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
            {
                return ServerHealth.Online;
            }

            if (code == 0
                || status.Contains("Offline", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Maintenance", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Down", StringComparison.OrdinalIgnoreCase))
            {
                return ServerHealth.Offline;
            }

            if (!string.IsNullOrWhiteSpace(status) || code.HasValue)
                return ServerHealth.Issues;

            return ServerHealth.Unknown;
        }
    }
}
