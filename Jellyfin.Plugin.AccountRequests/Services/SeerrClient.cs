using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.AccountRequests.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>
/// Talks to Seerr (or Jellyseerr) with its API key: imports a Jellyfin user, then sets their email and permissions.
/// </summary>
public class SeerrClient
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<SeerrClient> _logger;

    public SeerrClient(IHttpClientFactory httpFactory, ILogger<SeerrClient> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    /// <summary>Checks the address and key. Returns the Seerr version or throws with a readable reason.</summary>
    public async Task<string> TestAsync(PluginConfiguration config, CancellationToken ct)
    {
        using var client = Create(config);
        using (var me = await client.GetAsync("api/v1/auth/me", ct).ConfigureAwait(false))
        {
            await EnsureOk(me, "checking the API key", ct).ConfigureAwait(false);
        }

        var status = await client.GetFromJsonAsync<JsonObject>("api/v1/settings/about", ct).ConfigureAwait(false);
        var version = status?["version"]?.GetValue<string>() ?? "unknown";
        var main = await client.GetFromJsonAsync<JsonObject>("api/v1/settings/main", ct).ConfigureAwait(false);
        var serverType = main?["mediaServerType"]?.ToString();
        // MediaServerType: 1 Plex, 2 Jellyfin, 3 Emby, 4 not set up yet.
        if (serverType == "1")
        {
            throw new InvalidOperationException("Seerr is connected to Plex, not Jellyfin, so it can't import Jellyfin users.");
        }

        if (serverType == "4")
        {
            throw new InvalidOperationException("Seerr isn't connected to a media server yet. Finish its setup first.");
        }

        return version;
    }

    /// <summary>Imports the Jellyfin user into Seerr (or finds them if already there) and returns their Seerr id.</summary>
    public async Task<int> CreateUserAsync(PluginConfiguration config, Guid jellyfinUserId, string email, CancellationToken ct)
    {
        using var client = Create(config);
        var jfId = jellyfinUserId.ToString("N");

        int? seerrId = null;
        using (var resp = await client.PostAsJsonAsync("api/v1/user/import-from-jellyfin", new { jellyfinUserIds = new[] { jfId } }, ct).ConfigureAwait(false))
        {
            await EnsureOk(resp, "importing the user", ct).ConfigureAwait(false);
            var created = await resp.Content.ReadFromJsonAsync<JsonArray>(ct).ConfigureAwait(false);
            var first = created?.FirstOrDefault();
            if (first?["id"] is JsonNode id)
            {
                seerrId = id.GetValue<int>();
            }
        }

        // Seerr returns an empty list when the user was already imported, so look them up.
        seerrId ??= await FindUserAsync(client, jfId, ct).ConfigureAwait(false);
        if (seerrId is null)
        {
            throw new InvalidOperationException("Seerr didn't create the user. Check that Seerr is connected to this Jellyfin server.");
        }

        if (config.SeerrSetEmail && !string.IsNullOrWhiteSpace(email))
        {
            try
            {
                await SetEmailAsync(client, seerrId.Value, email, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                // Seerr refuses an email another user already has; the account still works.
                _logger.LogWarning(ex, "Created Seerr user {Id} but could not set their email", seerrId);
            }
        }

        if (!config.SeerrUseOwnDefaults)
        {
            using var perm = await client.PostAsJsonAsync($"api/v1/user/{seerrId}/settings/permissions", new { permissions = config.SeerrPermissions }, ct).ConfigureAwait(false);
            await EnsureOk(perm, "setting permissions", ct).ConfigureAwait(false);
        }

        return seerrId.Value;
    }

    internal static async Task<int?> FindUserAsync(HttpClient client, string jfId, CancellationToken ct)
    {
        for (var skip = 0; skip < 5000; skip += 100)
        {
            var page = await client.GetFromJsonAsync<JsonObject>($"api/v1/user?take=100&skip={skip}", ct).ConfigureAwait(false);
            var results = page?["results"]?.AsArray();
            if (results is null || results.Count == 0)
            {
                return null;
            }

            foreach (var u in results)
            {
                var id = u?["jellyfinUserId"]?.GetValue<string>();
                if (id is not null && string.Equals(id.Replace("-", string.Empty, StringComparison.Ordinal), jfId, StringComparison.OrdinalIgnoreCase))
                {
                    return u!["id"]!.GetValue<int>();
                }
            }
        }

        return null;
    }

    private static async Task SetEmailAsync(HttpClient client, int id, string email, CancellationToken ct)
    {
        var main = await client.GetFromJsonAsync<JsonObject>($"api/v1/user/{id}/settings/main", ct).ConfigureAwait(false) ?? new JsonObject();
        main["email"] = email;
        using var resp = await client.PostAsJsonAsync($"api/v1/user/{id}/settings/main", main, ct).ConfigureAwait(false);
        await EnsureOk(resp, "setting the email", ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A user's request limits from Seerr, for their own profile page. Each kind is null when there is no limit.
    /// Seerr counts requests over a rolling number of days, so "next" is when the oldest counted request
    /// leaves the window and one request comes back (null when none are used).
    /// </summary>
    public async Task<QuotaInfo?> GetQuotaAsync(PluginConfiguration config, Guid jellyfinUserId, CancellationToken ct)
    {
        using var client = Create(config);
        var seerrId = await FindUserAsync(client, jellyfinUserId.ToString("N"), ct).ConfigureAwait(false);
        if (seerrId is null)
        {
            return null;
        }

        var quota = await client.GetFromJsonAsync<JsonObject>($"api/v1/user/{seerrId}/quota", ct).ConfigureAwait(false);
        var movie = await ReadKindAsync(client, seerrId.Value, quota?["movie"] as JsonObject, "movie", ct).ConfigureAwait(false);
        var tv = await ReadKindAsync(client, seerrId.Value, quota?["tv"] as JsonObject, "tv", ct).ConfigureAwait(false);
        return new QuotaInfo(movie, tv);
    }

    private static async Task<QuotaKind?> ReadKindAsync(HttpClient client, int seerrId, JsonObject? q, string type, CancellationToken ct)
    {
        var limit = q?["limit"]?.GetValue<int>() ?? 0;
        var days = q?["days"]?.GetValue<int>() ?? 0;
        if (q is null || limit <= 0 || days <= 0)
        {
            return null;
        }

        var used = q["used"]?.GetValue<int>() ?? 0;
        var remaining = q["remaining"]?.GetValue<int>() ?? Math.Max(0, limit - used);
        DateTimeOffset? next = null;
        if (used > 0)
        {
            try
            {
                var page = await client.GetFromJsonAsync<JsonObject>($"api/v1/user/{seerrId}/requests?take=100&skip=0&sort=added", ct).ConfigureAwait(false);
                var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
                foreach (var r in page?["results"]?.AsArray() ?? new JsonArray())
                {
                    if (r?["type"]?.ToString() != type || r["status"]?.ToString() == "3")
                    {
                        continue;
                    }

                    if (DateTimeOffset.TryParse(r["createdAt"]?.ToString(), out var at) && at > cutoff)
                    {
                        var free = at.AddDays(days);
                        if (next is null || free < next)
                        {
                            next = free;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
            {
                // The counts are still right without the date.
            }
        }

        return new QuotaKind(limit, used, Math.Max(0, remaining), days, next);
    }

    private HttpClient Create(PluginConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(config.SeerrUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            throw new InvalidOperationException("Enter the Seerr address and API key first.");
        }

        if (!Uri.TryCreate(config.SeerrUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("The Seerr address must start with http:// or https://.");
        }

        var client = _httpFactory.CreateClient(SameHostRedirects.ClientName);
        client.BaseAddress = baseUri;
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Add("X-Api-Key", config.SeerrApiKey.Trim());
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static async Task EnsureOk(HttpResponseMessage resp, string step, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string? message = null;
        try
        {
            message = JsonNode.Parse(body)?["message"]?.GetValue<string>();
        }
        catch (JsonException)
        {
        }

        var reason = (int)resp.StatusCode switch
        {
            401 or 403 => "Seerr refused the API key",
            404 => "Seerr wasn't found at that address",
            _ => $"Seerr answered {(int)resp.StatusCode}"
        };
        throw new InvalidOperationException($"{reason} while {step}{(string.IsNullOrEmpty(message) ? "." : ": " + message)}");
    }
}

/// <summary>A user's Seerr limits. A kind is null when that kind has no limit.</summary>
public record QuotaInfo(QuotaKind? Movie, QuotaKind? Tv);

/// <summary>Requests allowed, used and left over a rolling number of days, and when the next one comes back.</summary>
public record QuotaKind(
    [property: System.Text.Json.Serialization.JsonPropertyName("limit")] int Limit,
    [property: System.Text.Json.Serialization.JsonPropertyName("used")] int Used,
    [property: System.Text.Json.Serialization.JsonPropertyName("remaining")] int Remaining,
    [property: System.Text.Json.Serialization.JsonPropertyName("days")] int Days,
    [property: System.Text.Json.Serialization.JsonPropertyName("next")] DateTimeOffset? Next);
