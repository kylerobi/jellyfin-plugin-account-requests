using System.Net.Mime;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.AccountRequests.Configuration;
using Jellyfin.Plugin.AccountRequests.Data;
using Jellyfin.Plugin.AccountRequests.Services;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Api;

[ApiController]
[Route("AccountRequests")]
public class AccountRequestsController : ControllerBase
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly AccountService _accounts;
    private readonly RequestStore _store;
    private readonly SignupGuard _guard;
    private readonly Turnstile _turnstile;
    private readonly SeerrClient _seerr;
    private readonly Mailer _mailer;
    private readonly LogoStore _logos;
    private readonly LoginLink _loginLink;
    private readonly IServerApplicationHost _host;
    private readonly ILogger<AccountRequestsController> _logger;

    public AccountRequestsController(
        AccountService accounts,
        RequestStore store,
        SignupGuard guard,
        Turnstile turnstile,
        SeerrClient seerr,
        Mailer mailer,
        LogoStore logos,
        LoginLink loginLink,
        IServerApplicationHost host,
        ILogger<AccountRequestsController> logger)
    {
        _accounts = accounts;
        _store = store;
        _guard = guard;
        _turnstile = turnstile;
        _seerr = seerr;
        _mailer = mailer;
        _logos = logos;
        _loginLink = loginLink;
        _host = host;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    private string FallbackBase => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    private string AdminName => User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "admin";

    // ---------------- Public (sign-in page) ----------------

    /// <summary>The sign-up page linked from the sign-in screen.</summary>
    [HttpGet("Signup")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult Signup() => Page("signup.html", PublicSettings());

    /// <summary>The welcome guide.</summary>
    [HttpGet("Welcome")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult Welcome() => Page("welcome.html", PublicSettings());

    /// <summary>Shared scripts and styles for the public pages and the dashboard page.</summary>
    [HttpGet("Assets/{name}")]
    [AllowAnonymous]
    public IActionResult Asset([FromRoute] string name)
    {
        if (name == "logo")
        {
            // The logo uploaded for the email header.
            if (_logos.Get() is not { } logo)
            {
                return NotFound();
            }

            Response.Headers.CacheControl = "no-cache";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(logo.Bytes, logo.Type);
        }

        if (name == "custom.css")
        {
            // The admin's own CSS, from Dashboard → Account Requests → Appearance.
            Response.Headers.CacheControl = "no-cache";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Content(Config.CustomCss ?? string.Empty, "text/css; charset=utf-8");
        }

        var type = name switch
        {
            "markdown.js" or "signup.js" or "badge.js" or "quota.js" => "text/javascript",
            "style.css" => "text/css",
            _ => null
        };
        if (type is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return Content(ReadResource(name), type + "; charset=utf-8");
    }

    /// <summary>Sends a request. Answers 400 with { error, field } when something needs fixing.</summary>
    [HttpPost("Requests")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> Submit([FromBody] SignupBody body, CancellationToken ct)
    {
        var c = Config;
        if (!c.AcceptRequests)
        {
            return BadRequest(new { error = "This server isn't taking account requests right now." });
        }

        // Bots fill in every field, including this hidden one.
        if (!string.IsNullOrEmpty(body.Website))
        {
            return Ok(new { ok = true });
        }

        var address = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!_guard.TryCount(address, c.MaxRequestsPerHour))
        {
            return StatusCode(429, new { error = "Too many requests from your network. Please try again in an hour." });
        }

        if (Turnstile.IsOn(c))
        {
            var captchaError = await _turnstile.VerifyAsync(c, body.CaptchaToken, address, ct).ConfigureAwait(false);
            if (captchaError is not null)
            {
                return BadRequest(new { error = captchaError, field = "captcha" });
            }
        }

        try
        {
            await _accounts.SubmitAsync(
                new SignupInput(body.FirstName ?? string.Empty, body.LastName ?? string.Empty, body.Email ?? string.Empty, body.Username ?? string.Empty, body.Password ?? string.Empty, body.ConfirmPassword ?? string.Empty),
                address,
                FallbackBase,
                ct).ConfigureAwait(false);
            return Ok(new { ok = true });
        }
        catch (SignupException ex)
        {
            return BadRequest(new { error = ex.Message, field = ex.Field });
        }
    }

    // ---------------- Admin ----------------

    /// <summary>For the avatar badge: how many requests are waiting.</summary>
    [HttpGet("Waiting")]
    [Authorize(Policy = "RequiresElevation")]
    public object Waiting()
    {
        Response.Headers.CacheControl = "no-store";
        return new { Count = _store.PendingCount() };
    }

    /// <summary>The signed-in user's own Seerr request limits, for their profile page. Nobody can ask for another user's.</summary>
    [HttpGet("Quota")]
    [Authorize]
    public async Task<IActionResult> Quota(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Config.SeerrEnabled || !Config.ShowSeerrQuota || !Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var me))
        {
            return Ok(new { available = false });
        }

        try
        {
            var q = await _seerr.GetQuotaAsync(Config, me, ct).ConfigureAwait(false);
            return Ok(q is null ? new { available = false } : (object)new { available = true, movie = q.Movie, tv = q.Tv });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Couldn't read a user's Seerr request limits");
            return Ok(new { available = false });
        }
    }

    [HttpGet("Requests")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult<List<AccountRequest>> List() => _store.All();

    [HttpPost("Requests/{id}/Approve")]
    [Authorize(Policy = "RequiresElevation")]
    public Task<IActionResult> Approve([FromRoute] Guid id, CancellationToken ct) =>
        Run(() => _accounts.ApproveAsync(id, AdminName, FallbackBase, ct));

    [HttpPost("Requests/{id}/Deny")]
    [Authorize(Policy = "RequiresElevation")]
    public Task<IActionResult> Deny([FromRoute] Guid id, [FromBody] DenyBody? body, CancellationToken ct) =>
        Run(() => _accounts.DenyAsync(id, AdminName, body?.Reason, FallbackBase, ct));

    [HttpPost("Requests/{id}/RetrySeerr")]
    [Authorize(Policy = "RequiresElevation")]
    public Task<IActionResult> RetrySeerr([FromRoute] Guid id, CancellationToken ct) =>
        Run(() => _accounts.RetrySeerrAsync(id, ct));

    [HttpPost("Requests/{id}/ResendEmail")]
    [Authorize(Policy = "RequiresElevation")]
    public Task<IActionResult> ResendEmail([FromRoute] Guid id, CancellationToken ct) =>
        Run(() => _accounts.ResendEmailAsync(id, FallbackBase, ct));

    [HttpDelete("Requests/{id}")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult Forget([FromRoute] Guid id)
    {
        try
        {
            _accounts.Forget(id);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { error = "Request not found." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Checks the saved Seerr address and API key.</summary>
    [HttpPost("Seerr/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestSeerr(CancellationToken ct)
    {
        try
        {
            var version = await _seerr.TestAsync(Config, ct).ConfigureAwait(false);
            return Ok(new { message = $"Connected to Seerr {version}." });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            return BadRequest(new { error = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach Seerr: " + ex.Message : ex.Message });
        }
    }

    /// <summary>Checks the saved Cloudflare Turnstile keys.</summary>
    [HttpPost("Captcha/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestCaptcha(CancellationToken ct)
    {
        var (ok, message) = await _turnstile.TestAsync(Config, ct).ConfigureAwait(false);
        return ok ? Ok(new { message }) : BadRequest(new { error = message });
    }

    /// <summary>Saves the logo for the email header. The body is the image itself (PNG, JPEG or GIF, up to 1 MB).</summary>
    [HttpPost("Logo")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> UploadLogo(CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await Request.Body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buffer, 0, read);
            if (ms.Length > LogoStore.MaxBytes)
            {
                return BadRequest(new { error = "That image is over 1 MB. Use a smaller one." });
            }
        }

        var bytes = ms.ToArray();
        if ((Request.ContentType ?? string.Empty).StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        {
            // { "Data": "<base64 image>" }, for callers that can only send JSON.
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var b64 = doc.RootElement.TryGetProperty("Data", out var d) || doc.RootElement.TryGetProperty("data", out d) ? d.GetString() : null;
                bytes = Convert.FromBase64String(b64 ?? string.Empty);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                return BadRequest(new { error = "Send the image itself, or JSON like {\"Data\":\"<base64>\"}." });
            }
        }

        var type = LogoStore.Sniff(bytes);
        if (type is null)
        {
            return BadRequest(new { error = "Use a PNG, JPEG or GIF image." });
        }

        _logos.Save(bytes, type);
        return Ok(new { message = "Logo saved." });
    }

    /// <summary>Removes the uploaded logo.</summary>
    [HttpDelete("Logo")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult DeleteLogo()
    {
        _logos.Delete();
        return NoContent();
    }

    /// <summary>Whether the Email Hub plugin can send for this one.</summary>
    [HttpGet("Email/Hub")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult EmailHubStatus() => Ok(new { installed = EmailHubBridge.IsInstalled, ready = EmailHubBridge.IsReady });

    /// <summary>Sends a test email with the saved SMTP settings.</summary>
    [HttpPost("Email/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestEmail([FromBody] TestEmailBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.To))
        {
            return BadRequest(new { error = "Enter an address to send the test to." });
        }

        try
        {
            await _accounts.SendSampleAsync(body.To.Trim(), FallbackBase, ct).ConfigureAwait(false);
            return Ok(new { message = "Sent a sample approval email. Check that inbox (and its spam folder)." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BadRequest(new { error = ex.InnerException is null ? ex.Message : ex.Message + " " + ex.InnerException.Message });
        }
    }

    /// <summary>The approval or denial email with sample details, using the settings on the page (saved or not).</summary>
    [HttpPost("Email/Preview")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> PreviewEmail([FromBody] PreviewBody body, CancellationToken ct)
    {
        var c = new PluginConfiguration
        {
            UseEmailHub = body.UseEmailHub,
            EmailStyled = body.EmailStyled,
            EmailAccentColor = body.EmailAccentColor ?? string.Empty,
            EmailHeaderColor = body.EmailHeaderColor ?? string.Empty,
            EmailLogoUrl = body.EmailLogoUrl ?? string.Empty,
            ApproveSubject = body.ApproveSubject ?? string.Empty,
            ApproveBody = body.ApproveBody ?? string.Empty,
            DenySubject = body.DenySubject ?? string.Empty,
            DenyBody = body.DenyBody ?? string.Empty,
            PublicUrl = body.PublicUrl ?? string.Empty,
            SeerrUrl = body.SeerrUrl ?? string.Empty
        };
        var (subject, html) = await _accounts.PreviewAsync(c, body.Kind != "deny", FallbackBase, ct).ConfigureAwait(false);
        return Ok(new { subject, html });
    }

    /// <summary>Adds or removes the sign-in page link to match the saved settings.</summary>
    [HttpPost("LoginLink")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult ApplyLoginLink()
    {
        var c = Config;
        _loginLink.Apply(c.ShowLoginLink && c.AcceptRequests, c.LoginLinkText);
        return Ok(new { present = _loginLink.IsPresent() });
    }

    [HttpGet("LoginLink")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult LoginLinkStatus() => Ok(new { present = _loginLink.IsPresent(), signupPath = _loginLink.BaseUrl + "/AccountRequests/Signup" });

    // ---------------- helpers ----------------

    private async Task<IActionResult> Run(Func<Task<AccountRequest>> action)
    {
        try
        {
            return Ok(await action().ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Account request action failed");
            return BadRequest(new { error = ex.Message });
        }
    }

    private object PublicSettings()
    {
        var c = Config;
        return new
        {
            acceptRequests = c.AcceptRequests,
            serverName = string.IsNullOrWhiteSpace(_host.FriendlyName) ? "Jellyfin" : _host.FriendlyName,
            title = c.SignupTitle,
            intro = c.SignupIntro,
            minPasswordLength = Math.Max(1, c.MinPasswordLength),
            welcomeEnabled = c.WelcomeEnabled && c.WelcomeSteps.Count > 0,
            welcomeAfterRequest = c.WelcomeAfterRequest,
            turnstileSiteKey = Turnstile.IsOn(c) ? c.TurnstileSiteKey.Trim() : string.Empty,
            emailsDecision = (c.EmailOnApprove || c.EmailOnDeny) && Mailer.IsConfigured(c),
            welcomeSteps = c.WelcomeEnabled ? c.WelcomeSteps : new List<WelcomeStep>(),
            serverUrl = AccountService.PublicBase(FallbackBase),
            seerrUrl = c.SeerrEnabled ? (c.SeerrUrl ?? string.Empty).TrimEnd('/') : string.Empty,
            blockedNameWords = SignupGuard.DefaultBlockedNameWords.Concat(Lines(c.BlockedNames).Where(x => !x.Contains(' ', StringComparison.Ordinal))),
            blockedFullNames = SignupGuard.DefaultBlockedFullNames.Concat(Lines(c.BlockedNames).Where(x => x.Contains(' ', StringComparison.Ordinal))),
            blockedDomains = SignupGuard.DefaultBlockedDomains.Concat(Lines(c.BlockedEmailDomains)),
            blockedEmailUsers = SignupGuard.DefaultBlockedEmailUsers,
            allowedDomains = Lines(c.AllowedEmailDomains)
        };
    }

    private static IEnumerable<string> Lines(string text) =>
        (text ?? string.Empty).Split('\n', ',').Select(x => SignupGuard.Collapse(x).TrimStart('@').ToLowerInvariant()).Where(x => x.Length > 0);

    private ContentResult Page(string resource, object settings)
    {
        var html = ReadResource(resource)
            .Replace("/*SETTINGS*/null", JsonSerializer.Serialize(settings, WebJson), StringComparison.Ordinal);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Frame-Options"] = "DENY";
        Response.Headers["Referrer-Policy"] = "same-origin";
        return Content(html, "text/html; charset=utf-8");
    }

    private static string ReadResource(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream($"Jellyfin.Plugin.AccountRequests.Web.{name}")
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public class SignupBody
{
    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? ConfirmPassword { get; set; }

    /// <summary>Cloudflare Turnstile token, when the CAPTCHA is on.</summary>
    public string? CaptchaToken { get; set; }

    /// <summary>Hidden honeypot field; people leave it empty.</summary>
    public string? Website { get; set; }
}

public class DenyBody
{
    public string? Reason { get; set; }
}

public class PreviewBody
{
    /// <summary>Which email: approve or deny.</summary>
    public string? Kind { get; set; }

    public bool UseEmailHub { get; set; }

    public bool EmailStyled { get; set; }

    public string? EmailAccentColor { get; set; }

    public string? EmailHeaderColor { get; set; }

    public string? EmailLogoUrl { get; set; }

    public string? ApproveSubject { get; set; }

    public string? ApproveBody { get; set; }

    public string? DenySubject { get; set; }

    public string? DenyBody { get; set; }

    public string? PublicUrl { get; set; }

    public string? SeerrUrl { get; set; }
}

public class TestEmailBody
{
    public string? To { get; set; }
}
