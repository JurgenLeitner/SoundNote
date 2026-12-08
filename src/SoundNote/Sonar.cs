using System.Net.Http;
using System.Text.Json;

namespace SoundNote;

/// <summary>
/// Reads SteelSeries Sonar's routing (which physical device each Sonar virtual device plays to)
/// from the local web server that SteelSeries GG runs. The API is unofficial: if anything fails,
/// Sonar info is simply treated as unavailable.
/// </summary>
internal sealed class SonarClient : IDisposable
{
    private static readonly string CorePropsPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "SteelSeries", "SteelSeries Engine 3", "coreProps.json");

    private readonly HttpClient _http;
    private string? _sonarUrl;
    private DateTime _nextDiscovery = DateTime.MinValue;

    public SonarClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            // GG's local discovery endpoint uses a self-signed certificate; only trust it on loopback.
            ServerCertificateCustomValidationCallback = (req, _, _, _) =>
                req.RequestUri is { IsLoopback: true },
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(1500) };
    }

    public static bool IsSonarDevice(AudioDevice? d) =>
        d != null && d.Name.Contains("SteelSeries Sonar", StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns the Sonar state, or null if Sonar is not running / not reachable.</summary>
    public async Task<SonarState?> GetStateAsync()
    {
        if (!File.Exists(CorePropsPath)) return null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_sonarUrl == null)
            {
                if (DateTime.UtcNow < _nextDiscovery) return null;
                _sonarUrl = await DiscoverAsync();
                if (_sonarUrl == null) { _nextDiscovery = DateTime.UtcNow.AddSeconds(10); return null; }
            }
            try
            {
                var mode = JsonSerializer.Deserialize<string>(await _http.GetStringAsync(_sonarUrl + "/mode/")) ?? "classic";
                var routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (mode.Equals("stream", StringComparison.OrdinalIgnoreCase))
                {
                    using var doc = JsonDocument.Parse(await _http.GetStringAsync(_sonarUrl + "/streamRedirections"));
                    foreach (var e in doc.RootElement.EnumerateArray())
                        if (e.TryGetProperty("streamRedirectionId", out var id) && e.TryGetProperty("deviceId", out var dev))
                            routes[id.GetString() ?? ""] = dev.GetString() ?? "";
                }
                else
                {
                    using var doc = JsonDocument.Parse(await _http.GetStringAsync(_sonarUrl + "/classicRedirections"));
                    foreach (var e in doc.RootElement.EnumerateArray())
                        if (e.TryGetProperty("id", out var id) && e.TryGetProperty("deviceId", out var dev))
                            routes[id.GetString() ?? ""] = dev.GetString() ?? "";
                }
                return new SonarState(mode, routes);
            }
            catch
            {
                _sonarUrl = null; // Sonar may have restarted on a new port: rediscover once.
            }
        }
        return null;
    }

    private async Task<string?> DiscoverAsync()
    {
        try
        {
            using var props = JsonDocument.Parse(await File.ReadAllTextAsync(CorePropsPath));
            if (!props.RootElement.TryGetProperty("ggEncryptedAddress", out var addr)) return null;
            using var sub = JsonDocument.Parse(await _http.GetStringAsync($"https://{addr.GetString()}/subApps"));
            var sonar = sub.RootElement.GetProperty("subApps").GetProperty("sonar");
            if (!sonar.GetProperty("isRunning").GetBoolean()) return null;
            var url = sonar.GetProperty("metadata").GetProperty("webServerAddress").GetString();
            return string.IsNullOrEmpty(url) ? null : url.TrimEnd('/');
        }
        catch { return null; }
    }

    /// <summary>Routes a Sonar channel (e.g. "game", or "monitoring" in streamer mode) to a physical device.</summary>
    public async Task<bool> SetRouteAsync(SonarState state, string key, string deviceId)
    {
        if (_sonarUrl == null) return false;
        var path = state.IsStreamMode ? "streamRedirections" : "classicRedirections";
        try
        {
            using var resp = await _http.PutAsync($"{_sonarUrl}/{path}/{key}/deviceId/{Uri.EscapeDataString(deviceId)}", null);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public void Dispose() => _http.Dispose();
}

internal sealed record SonarState(string Mode, IReadOnlyDictionary<string, string> Routes)
{
    public bool IsStreamMode => Mode.Equals("stream", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sonar channel (game, chat, media, aux, mic) for a Sonar virtual device name.</summary>
    public static (string key, string label)? Channel(string windowsName)
    {
        var n = windowsName.ToLowerInvariant();
        if (n.Contains("gaming") || n.Contains("- game")) return ("game", "Game");
        if (n.Contains("chat")) return ("chat", "Chat");
        if (n.Contains("media")) return ("media", "Media");
        if (n.Contains("aux")) return ("aux", "Aux");
        if (n.Contains("microphone") || n.Contains("- mic")) return ("mic", "Mic");
        return null;
    }

    /// <summary>
    /// The physical device ID that a Sonar virtual device routes to, plus a short label.
    /// Classic mode routes each channel separately; streamer mode sends everything you hear to "monitoring".
    /// </summary>
    public (string deviceId, string label, string key)? Route(AudioDevice sonarDevice, bool isInput)
    {
        var ch = Channel(sonarDevice.Name);
        string key;
        string label;
        if (isInput) { key = "mic"; label = "Mic"; }
        else if (IsStreamMode) { key = "monitoring"; label = ch?.label ?? "Monitor"; }
        else if (ch is { } c && c.key != "mic") { key = c.key; label = c.label; }
        else return null;
        return Routes.TryGetValue(key, out var id) && !string.IsNullOrEmpty(id) ? (id, label, key) : null;
    }
}
