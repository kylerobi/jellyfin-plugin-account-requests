using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.AccountRequests.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>Checks Cloudflare Turnstile tokens from the sign-up page.</summary>
public class Turnstile
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<Turnstile> _logger;

    public Turnstile(IHttpClientFactory httpFactory, ILogger<Turnstile> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    /// <summary>Where tokens are checked. Tests can point this at a fake with ACCOUNTREQUESTS_TEST_TURNSTILE_URL.</summary>
    internal static string VerifyUrl { get; set; } =
        Environment.GetEnvironmentVariable("ACCOUNTREQUESTS_TEST_TURNSTILE_URL") is { Length: > 0 } url
            ? url
            : "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    public static bool IsOn(PluginConfiguration c) =>
        c.CaptchaEnabled && !string.IsNullOrWhiteSpace(c.TurnstileSiteKey) && !string.IsNullOrWhiteSpace(c.TurnstileSecretKey);

    /// <summary>Returns a message for the person, or null if the token is good. Fails closed if Cloudflare can't be reached.</summary>
    public async Task<string?> VerifyAsync(PluginConfiguration c, string? token, string? remoteIp, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return "Please complete the \"I'm not a robot\" check.";
        }

        try
        {
            using var client = _httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var form = new Dictionary<string, string>
            {
                ["secret"] = c.TurnstileSecretKey.Trim(),
                ["response"] = token
            };
            if (!string.IsNullOrEmpty(remoteIp) && remoteIp != "unknown")
            {
                form["remoteip"] = remoteIp;
            }

            using var resp = await client.PostAsync(VerifyUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
            var result = await resp.Content.ReadFromJsonAsync<VerifyResult>(ct).ConfigureAwait(false);
            if (result?.Success == true)
            {
                return null;
            }

            var codes = result?.ErrorCodes ?? Array.Empty<string>();
            if (codes.Any(x => x is "invalid-input-secret" or "missing-input-secret"))
            {
                _logger.LogError("Cloudflare Turnstile rejected the secret key; check it in Dashboard → Account Requests");
                return "The sign-up check isn't set up correctly. Please tell the server owner.";
            }

            _logger.LogInformation("Turnstile check failed: {Codes}", string.Join(", ", codes));
            return codes.Contains("timeout-or-duplicate")
                ? "The \"I'm not a robot\" check expired. Please do it again."
                : "The \"I'm not a robot\" check didn't pass. Please try again.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Could not reach Cloudflare Turnstile");
            return "Couldn't run the \"I'm not a robot\" check. Please try again in a minute.";
        }
    }

    private sealed class VerifyResult
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; set; }
    }
}
