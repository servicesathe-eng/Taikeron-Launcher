using System.Net;
using System.Net.Http;
using System.IO;
using System.Text.Json;

namespace Taikeron.Launcher.Services;

// The channel is local launcher state; the public manifest format stays unchanged.
public static class MapReleaseChannels
{
    public static string Normalize(string? channel) =>
        string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase) ? "beta" : "stable";

    public static string Other(string channel) => Normalize(channel) == "beta" ? "stable" : "beta";

    public static bool IsDowngrade(string? installed, string? target) =>
        Version.TryParse(installed, out var current) &&
        Version.TryParse(target, out var desired) && desired < current;

    public static async Task<T?> ReadAsync<T>(
        HttpClient client, string stableUrl, string betaUrl, string channel, string product,
        Func<T, (string Product, string Channel, bool Available, string Version, string Url, string Sha256, long Bytes)> describe,
        bool forceRefresh = false, CancellationToken cancellationToken = default) where T : class
    {
        channel = Normalize(channel);
        var url = channel == "beta" ? betaUrl : stableUrl;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            forceRefresh ? $"{url}?refresh={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}" : url);
        if (forceRefresh)
        {
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                { NoCache = true, NoStore = true };
            request.Headers.Pragma.ParseAdd("no-cache");
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        // A channel may not yet be published. Never silently substitute the other channel.
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<T>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, cancellationToken);
        if (manifest is null) throw new InvalidDataException("Manifeste vide.");
        var info = describe(manifest);
        if (!string.Equals(info.Product, product, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(info.Channel, channel, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Manifeste {product} du canal {channel} incorrect.");
        if (!info.Available) return null;
        if (!Version.TryParse(info.Version, out _) ||
            !Uri.TryCreate(info.Url, UriKind.Absolute, out var download) || download.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(info.Sha256) || info.Bytes <= 0)
            throw new InvalidDataException($"Le manifeste {product} du canal {channel} ne contient pas de portable vérifiable.");
        return manifest;
    }
}
