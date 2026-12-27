using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.AccountRequests.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    // ---- Sign-up ----

    /// <summary>When off, the sign-up page says requests are closed and new requests are refused.</summary>
    public bool AcceptRequests { get; set; } = true;

    /// <summary>Address people open Jellyfin on, used in emails and links (e.g. https://jellyfin.example.com).</summary>
    public string PublicUrl { get; set; } = string.Empty;

    public string SignupTitle { get; set; } = "Request an account";

    public string SignupIntro { get; set; } = "Fill this in and the server owner will review your request. You'll be able to sign in once it's approved.";

    public int MinPasswordLength { get; set; } = 8;

    /// <summary>New requests are refused while this many are waiting.</summary>
    public int MaxPendingRequests { get; set; } = 25;

    /// <summary>Requests one address (IP) can send per hour.</summary>
    public int MaxRequestsPerHour { get; set; } = 3;

    /// <summary>Extra email domains to refuse, one per line (on top of the built-in throwaway list).</summary>
    public string BlockedEmailDomains { get; set; } = string.Empty;

    /// <summary>If set, only these email domains are accepted, one per line.</summary>
    public string AllowedEmailDomains { get; set; } = string.Empty;

    /// <summary>Extra names to refuse, one per line ("john doe" or just "test").</summary>
    public string BlockedNames { get; set; } = string.Empty;

    // ---- CAPTCHA (Cloudflare Turnstile) ----

    public bool CaptchaEnabled { get; set; }

    public string TurnstileSiteKey { get; set; } = string.Empty;

    public string TurnstileSecretKey { get; set; } = string.Empty;

    // ---- Sign-in page link ----

    public bool ShowLoginLink { get; set; } = true;

    public string LoginLinkText { get; set; } = "Don't have an account? Request one";

    // ---- Admin avatar badge ----

    /// <summary>Show administrators how many requests are waiting, on their avatar and in the profile menu.</summary>
    public bool ShowWaitingBadge { get; set; } = true;

    /// <summary>Show each person their own Seerr request limits on their profile page (needs Seerr).</summary>
    public bool ShowSeerrQuota { get; set; } = true;

    // ---- Default permissions for approved accounts ----

    /// <summary>When set, approved accounts copy this user's permissions and settings instead of the options below.</summary>
    public string TemplateUserId { get; set; } = string.Empty;

    public bool EnableAllFolders { get; set; }

    public string[] EnabledFolders { get; set; } = Array.Empty<string>();

    public bool EnableContentDownloading { get; set; }

    public bool EnableRemoteAccess { get; set; } = true;

    public bool EnableLiveTvAccess { get; set; }

    public bool EnableVideoTranscoding { get; set; } = true;

    public bool EnableAudioTranscoding { get; set; } = true;

    public bool EnablePublicSharing { get; set; }

    public bool EnableSyncPlay { get; set; } = true;

    public bool HideFromLoginScreen { get; set; } = true;

    public int MaxActiveSessions { get; set; }

    /// <summary>Remote streaming limit in Mbps; 0 means no limit.</summary>
    public int RemoteBitrateLimitMbps { get; set; }

    // ---- Seerr ----

    public bool SeerrEnabled { get; set; }

    public string SeerrUrl { get; set; } = string.Empty;

    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>When true, Seerr's own default permissions are kept and <see cref="SeerrPermissions"/> is ignored.</summary>
    public bool SeerrUseOwnDefaults { get; set; } = true;

    public long SeerrPermissions { get; set; } = 32;

    public bool SeerrSetEmail { get; set; } = true;

    // ---- Email ----

    /// <summary>Send through the Email Hub plugin, with its mail server and look. This plugin's own are used while Email Hub isn't ready.</summary>
    public bool UseEmailHub { get; set; }

    public string SmtpHost { get; set; } = string.Empty;

    public int SmtpPort { get; set; } = 587;

    public bool SmtpUseTls { get; set; } = true;

    public string SmtpUsername { get; set; } = string.Empty;

    public string SmtpPassword { get; set; } = string.Empty;

    public string SmtpFromAddress { get; set; } = string.Empty;

    public string SmtpFromName { get; set; } = "Jellyfin";

    public bool EmailOnApprove { get; set; }

    public string ApproveSubject { get; set; } = "Your Jellyfin account is ready";

    // Earlier versions saved this text as the default. It upgrades to the new default when settings load,
    // so people who never edited the message get the new one; edited messages are left alone.
    private const string OldApproveBody =
        "<p>Hi {firstName},</p>\n<p>Your account on {serverName} has been approved. You can sign in now with the username <strong>{username}</strong> and the password you chose.</p>\n<p><a href=\"{serverUrl}\">Open Jellyfin</a></p>\n<p>New here? <a href=\"{welcomeUrl}\">Read the welcome guide</a>.</p>";

    private const string OldDenyBody =
        "<p>Hi {firstName},</p>\n<p>Sorry, your request for an account on {serverName} wasn't approved.</p>\n<p>{reason}</p>";

    private const string PreviousApproveBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">You're in, {firstName}!</h1>\n"
        + "<p style=\"margin:0 0 22px;color:#555\">Your account on <strong>{serverName}</strong> has been approved.</p>\n"
        + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 26px;background:#f4f7f5;border-radius:12px\"><tr><td style=\"padding:18px 22px;font-size:15px;color:#333\">\n"
        + "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Username</div>\n"
        + "<div style=\"font-size:19px;font-weight:700;margin:2px 0 14px\">{username}</div>\n"
        + "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Password</div>\n"
        + "<div style=\"margin-top:2px\">The one you chose when you asked for an account</div>\n"
        + "</td></tr></table>\n"
        + "<p style=\"margin:0 0 26px\"><a href=\"{serverUrl}\" style=\"display:inline-block;background:{accentColor};color:#ffffff;text-decoration:none;font-weight:700;padding:14px 34px;border-radius:999px\">Open {serverName}</a></p>\n"
        + "<p style=\"margin:0;color:#777;font-size:14px\">New here? <a href=\"{welcomeUrl}\" style=\"color:{accentColor}\">Read the welcome guide</a> to get set up.</p>";

    private const string DefaultApproveBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">You're in, {firstName}!</h1>\n"
        + "<p style=\"margin:0 0 22px;color:#555\">Your account on <strong>{serverName}</strong> has been approved.</p>\n"
        + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 26px;background:#f4f7f5;border-radius:12px\"><tr><td style=\"padding:18px 22px;font-size:15px;color:#333\">\n"
        + "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Username</div>\n"
        + "<div style=\"font-size:19px;font-weight:700;margin:2px 0 14px\">{username}</div>\n"
        + "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Password</div>\n"
        + "<div style=\"margin-top:2px\">The one you chose when you asked for an account</div>\n"
        + "</td></tr></table>\n"
        + "<p style=\"margin:0 0 26px\"><a href=\"{serverUrl}\" style=\"display:inline-block;background:{accentColor};color:#ffffff;text-decoration:none;font-weight:700;padding:14px 34px;border-radius:999px\">Open {serverName}</a></p>\n"
        + "<p style=\"margin:0;color:#777;font-size:14px\">New here? <a href=\"{welcomeUrl}\" style=\"color:{accentColor}\">Read the welcome guide</a> to get set up.</p>\n"
        + "{passwordResetNote}";

    private const string DefaultDenyBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">About your request, {firstName}</h1>\n"
        + "<p style=\"margin:0 0 18px;color:#555\">Thanks for asking for an account on <strong>{serverName}</strong>. Sorry, it wasn't approved this time.</p>\n"
        + "<p style=\"margin:0;color:#333\">{reason}</p>";

    private string _approveBody = DefaultApproveBody;

    private string _denyBody = DefaultDenyBody;

    public string ApproveBody
    {
        get => _approveBody;
        set => _approveBody = string.IsNullOrWhiteSpace(value) || value is OldApproveBody or PreviousApproveBody ? DefaultApproveBody : value;
    }

    public bool EmailOnDeny { get; set; }

    public string DenySubject { get; set; } = "Your Jellyfin account request";

    public string DenyBody
    {
        get => _denyBody;
        set => _denyBody = string.IsNullOrWhiteSpace(value) || value == OldDenyBody ? DefaultDenyBody : value;
    }

    /// <summary>Wrap emails in the plugin's layout (a coloured header with the logo, a card and a footer).</summary>
    public bool EmailStyled { get; set; } = true;

    /// <summary>Logo for the email header. Blank uses the web client's own logo.</summary>
    public string EmailLogoUrl { get; set; } = string.Empty;

    /// <summary>Colour of buttons and links, and the {accentColor} placeholder. Also the header colour unless one is set below.</summary>
    public string EmailAccentColor { get; set; } = "#096b48";

    /// <summary>Header background. Blank uses the accent colour. A light colour (such as white, for a logo with a white background) gets a thin accent line on top.</summary>
    public string EmailHeaderColor { get; set; } = string.Empty;

    /// <summary>If set, an email goes here whenever a new request comes in.</summary>
    public string AdminNotifyEmail { get; set; } = string.Empty;

    // ---- Appearance ----

    /// <summary>CSS added to the sign-up page and the welcome guide, after the built-in styles.</summary>
    public string CustomCss { get; set; } = string.Empty;

    // ---- Welcome guide ----

    public bool WelcomeEnabled { get; set; }

    /// <summary>Show the welcome guide right after someone sends a request.</summary>
    public bool WelcomeAfterRequest { get; set; } = true;

    public List<WelcomeStep> WelcomeSteps { get; set; } = new();
}

public class WelcomeStep
{
    public string Title { get; set; } = string.Empty;

    public string Markdown { get; set; } = string.Empty;
}
