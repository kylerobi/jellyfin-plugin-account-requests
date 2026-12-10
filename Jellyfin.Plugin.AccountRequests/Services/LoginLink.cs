using System.Net;
using System.Text.RegularExpressions;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Branding;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>
/// Puts the "Request an account" link on the sign-in page by adding it to Jellyfin's login disclaimer
/// (Dashboard → General → Branding), which the sign-in page shows as Markdown/HTML. Anything else in the disclaimer is kept.
/// </summary>
public partial class LoginLink
{
    private const string Start = "<!-- account-requests:start -->";
    private const string End = "<!-- account-requests:end -->";

    private readonly IServerConfigurationManager _config;

    public LoginLink(IServerConfigurationManager config)
    {
        _config = config;
    }

    public string BaseUrl => (((NetworkConfiguration)_config.GetConfiguration("network")).BaseUrl ?? string.Empty).TrimEnd('/');

    public bool IsPresent()
    {
        var branding = (BrandingOptions)_config.GetConfiguration("branding");
        return (branding.LoginDisclaimer ?? string.Empty).Contains(Start, StringComparison.Ordinal);
    }

    /// <summary>Adds, updates or removes the link. Returns true if the disclaimer changed.</summary>
    public bool Apply(bool show, string text)
    {
        var branding = (BrandingOptions)_config.GetConfiguration("branding");
        var current = branding.LoginDisclaimer ?? string.Empty;
        var without = BlockRegex().Replace(current, string.Empty).TrimEnd();

        string updated;
        if (show)
        {
            var label = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(text) ? "Request an account" : text.Trim());
            var block = $"{Start}\n<p class=\"accountRequestsLink\" style=\"text-align:center;margin-top:1em\"><a is=\"emby-linkbutton\" class=\"button-link\" href=\"{BaseUrl}/AccountRequests/Signup\">{label}</a></p>\n{End}";
            updated = without.Length == 0 ? block : without + "\n\n" + block;
        }
        else
        {
            updated = without;
        }

        if (updated == current)
        {
            return false;
        }

        branding.LoginDisclaimer = updated;
        _config.SaveConfiguration("branding", branding);
        return true;
    }

    [GeneratedRegex(@"\s*<!-- account-requests:start -->.*?<!-- account-requests:end -->", RegexOptions.Singleline)]
    private static partial Regex BlockRegex();
}
