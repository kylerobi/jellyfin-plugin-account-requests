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
                _logger.LogError(
                    "Cloudflare Turnstile rejected the secret key ({Codes}). Re-paste it in Dashboard → Account Requests → Sign-up page and press \"Save and test\". {Hint}",
                    string.Join(", ", codes),
                    KeyHint(c));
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

    /// <summary>
    /// Checks the saved keys against Cloudflare with a dummy token. A good secret gets "invalid-input-response"
    /// (the token is fake); a bad one gets "invalid-input-secret". Returns (ok, message).
    /// </summary>
    public async Task<(bool Ok, string Message)> TestAsync(PluginConfiguration c, CancellationToken ct)
    {
        var site = c.TurnstileSiteKey?.Trim() ?? string.Empty;
        var secret = c.TurnstileSecretKey?.Trim() ?? string.Empty;
        if (site.Length == 0 || secret.Length == 0)
        {
            return (false, "Enter both the site key and the secret key.");
        }

        var hint = KeyHint(c);
        try
        {
            using var client = _httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var form = new Dictionary<string, string> { ["secret"] = secret, ["response"] = "account-requests-settings-test" };
            using var resp = await client.PostAsync(VerifyUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
            var result = await resp.Content.ReadFromJsonAsync<VerifyResult>(ct).ConfigureAwait(false);
            var codes = result?.ErrorCodes ?? Array.Empty<string>();
            if (codes.Any(x => x is "invalid-input-secret" or "missing-input-secret"))
            {
                return (false, "Cloudflare doesn't recognise this secret key. Copy it again from Cloudflare → Turnstile → your widget → Settings, paste it here, and test again." + (hint.Length > 0 ? " " + hint : string.Empty));
            }

            if (result?.Success == true || codes.Any(x => x is "invalid-input-response" or "timeout-or-duplicate"))
            {
                return hint.Length > 0
                    ? (false, "Cloudflare accepted the secret key, but: " + hint)
                    : (true, "Cloudflare accepted the secret key. Open the sign-up page to check the box appears.");
            }

            return (false, "Cloudflare answered: " + (codes.Length > 0 ? string.Join(", ", codes) : "HTTP " + (int)resp.StatusCode));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return (false, "Couldn't reach challenges.cloudflare.com from Jellyfin: " + ex.Message);
        }
    }

    /// <summary>Warns about keys that look wrong, without showing them. Empty when they look fine.</summary>
    internal static string KeyHint(PluginConfiguration c)
    {
        var site = c.TurnstileSiteKey?.Trim() ?? string.Empty;
        var secret = c.TurnstileSecretKey?.Trim() ?? string.Empty;
        if (site.Length > 0 && site == secret)
        {
            return "The site key and secret key are the same; they should be two different keys.";
        }

        if (site.StartsWith("0x", StringComparison.Ordinal) && secret.StartsWith("0x", StringComparison.Ordinal) && site.Length > secret.Length)
        {
            return "The keys look swapped: the secret key is the longer of the two.";
        }

        if (secret.Length > 0 && !secret.StartsWith("0x", StringComparison.Ordinal) && !secret.StartsWith("1x", StringComparison.Ordinal) && !secret.StartsWith("2x", StringComparison.Ordinal) && !secret.StartsWith("3x", StringComparison.Ordinal))
        {
            return $"The secret key doesn't look like a Turnstile key (they start with 0x; this one is {secret.Length} characters). A browser or password manager may have filled it in.";
        }

        return string.Empty;
    }

    private sealed class VerifyResult
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; set; }
    }
}
