using Jellyfin.Plugin.AccountRequests.Configuration;
using Jellyfin.Plugin.AccountRequests.Data;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Users;
using MediaBrowser.Common.Plugins;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Services;

public record SignupInput(string FirstName, string LastName, string Email, string Username, string Password, string ConfirmPassword);

public class SignupException : Exception
{
    public SignupException(string message, string? field = null)
        : base(message)
    {
        Field = field;
    }

    public string? Field { get; }
}

/// <summary>
/// The request lifecycle. A request makes a disabled, hidden Jellyfin user straight away with the chosen password, so the
/// password is never stored by this plugin and the username is held while the request waits. Approving enables that user
/// with the default permissions; denying deletes it.
/// </summary>
public class AccountService
{
    private readonly IUserManager _users;
    private readonly IServerApplicationHost _host;
    private readonly IPluginManager _plugins;
    private readonly RequestStore _store;
    private readonly SeerrClient _seerr;
    private readonly Mailer _mailer;
    private readonly ILogger<AccountService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AccountService(IUserManager users, IServerApplicationHost host, IPluginManager plugins, RequestStore store, SeerrClient seerr, Mailer mailer, ILogger<AccountService> logger)
    {
        _users = users;
        _host = host;
        _plugins = plugins;
        _store = store;
        _seerr = seerr;
        _mailer = mailer;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    public async Task<AccountRequest> SubmitAsync(SignupInput input, string? remoteAddress, string fallbackBaseUrl, CancellationToken ct)
    {
        var c = Config;
        var first = SignupGuard.Collapse(input.FirstName ?? string.Empty);
        var last = SignupGuard.Collapse(input.LastName ?? string.Empty);
        var email = (input.Email ?? string.Empty).Trim();
        var username = (input.Username ?? string.Empty).Trim();
        var password = input.Password ?? string.Empty;

        var err = SignupGuard.CheckName(first, last, c);
        if (err is not null)
        {
            throw new SignupException(err, "name");
        }

        err = SignupGuard.CheckEmail(email, c);
        if (err is not null)
        {
            throw new SignupException(err, "email");
        }

        err = SignupGuard.CheckUsername(username);
        if (err is not null)
        {
            throw new SignupException(err, "username");
        }

        err = SignupGuard.CheckPassword(password, input.ConfirmPassword ?? string.Empty, username, c);
        if (err is not null)
        {
            throw new SignupException(err, "password");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_store.PendingCount() >= Math.Max(1, c.MaxPendingRequests))
            {
                throw new SignupException("There are too many requests waiting right now. Please try again later.");
            }

            if (_store.EmailInUse(email))
            {
                throw new SignupException("There's already a request or account with that email address.", "email");
            }

            if (_users.GetUserByName(username) is not null)
            {
                throw new SignupException("That username is taken. Please pick another.", "username");
            }

            Jellyfin.Database.Implementations.Entities.User user;
            try
            {
                user = await _users.CreateUserAsync(username).ConfigureAwait(false);
            }
            catch (ArgumentException ex)
            {
                throw new SignupException(ex.Message.Contains("exists", StringComparison.OrdinalIgnoreCase)
                    ? "That username is taken. Please pick another."
                    : "That username isn't allowed. Please pick another.", "username");
            }

            try
            {
                // Lock the account first, then set the password.
                var policy = _users.GetUserDto(user, string.Empty).Policy;
                policy.IsDisabled = true;
                policy.IsHidden = true;
                policy.IsAdministrator = false;
                policy.EnableAllFolders = false;
                policy.EnabledFolders = Array.Empty<Guid>();
                policy.EnableRemoteAccess = false;
                await _users.UpdatePolicyAsync(user.Id, policy).ConfigureAwait(false);
                await _users.ChangePassword(user.Id, password).ConfigureAwait(false);
            }
            catch
            {
                await _users.DeleteUserAsync(user.Id).ConfigureAwait(false);
                throw;
            }

            var request = new AccountRequest
            {
                JellyfinUserId = user.Id,
                Username = user.Username,
                Email = email,
                FirstName = first,
                LastName = last,
                RemoteAddress = remoteAddress
            };
            _store.Add(request);
            _logger.LogInformation("New account request for {Username}", request.Username);

            if (!string.IsNullOrWhiteSpace(c.AdminNotifyEmail) && Mailer.IsConfigured(c))
            {
                var baseUrl = PublicBase(fallbackBaseUrl);
                var body = $"<p>{System.Net.WebUtility.HtmlEncode(first + " " + last)} ({System.Net.WebUtility.HtmlEncode(email)}) asked for an account with the username <strong>{System.Net.WebUtility.HtmlEncode(request.Username)}</strong>.</p><p><a href=\"{baseUrl}/web/#/configurationpage?name=Account%20Requests\">Review requests</a></p>";
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _mailer.SendAsync(c, c.AdminNotifyEmail.Trim(), "New Jellyfin account request: " + request.Username, body, ServerName, baseUrl, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not email the new-request notice");
                    }
                });
            }

            return request;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AccountRequest> ApproveAsync(Guid id, string decidedBy, string fallbackBaseUrl, CancellationToken ct)
    {
        var c = Config;
        var request = _store.Get(id) ?? throw new KeyNotFoundException("Request not found.");
        if (request.Status != RequestStatus.Pending)
        {
            throw new InvalidOperationException($"This request was already {request.Status.ToString().ToLowerInvariant()}.");
        }

        var user = _users.GetUserById(request.JellyfinUserId)
            ?? throw new InvalidOperationException("The Jellyfin user for this request no longer exists (was it deleted?). Deny the request instead.");

        var policy = _users.GetUserDto(user, string.Empty).Policy;
        Guid.TryParse(c.TemplateUserId, out var templateId);
        var template = templateId == Guid.Empty ? null : _users.GetUserById(templateId);
        if (template is not null)
        {
            var dto = _users.GetUserDto(template, string.Empty);
            var copy = dto.Policy;
            copy.IsAdministrator = false;
            copy.IsDisabled = false;
            copy.InvalidLoginAttemptCount = 0;
            copy.AuthenticationProviderId = policy.AuthenticationProviderId;
            copy.PasswordResetProviderId = policy.PasswordResetProviderId;
            await _users.UpdatePolicyAsync(user.Id, copy).ConfigureAwait(false);
            await _users.UpdateConfigurationAsync(user.Id, dto.Configuration).ConfigureAwait(false);
        }
        else
        {
            ApplyDefaults(policy, c);
            await _users.UpdatePolicyAsync(user.Id, policy).ConfigureAwait(false);
        }

        request.Status = RequestStatus.Approved;
        request.DecidedUtc = DateTime.UtcNow;
        request.DecidedBy = decidedBy;
        _store.Update(request);
        _logger.LogInformation("Approved account request for {Username}", request.Username);

        if (c.SeerrEnabled)
        {
            await CreateSeerrAsync(request, ct).ConfigureAwait(false);
        }

        if (c.EmailOnApprove)
        {
            await SendDecisionAsync(request, approved: true, fallbackBaseUrl, ct).ConfigureAwait(false);
        }

        return _store.Get(id)!;
    }

    public async Task<AccountRequest> DenyAsync(Guid id, string decidedBy, string? reason, string fallbackBaseUrl, CancellationToken ct)
    {
        var c = Config;
        var request = _store.Get(id) ?? throw new KeyNotFoundException("Request not found.");
        if (request.Status != RequestStatus.Pending)
        {
            throw new InvalidOperationException($"This request was already {request.Status.ToString().ToLowerInvariant()}.");
        }

        var user = _users.GetUserById(request.JellyfinUserId);
        if (user is not null)
        {
            var policy = _users.GetUserDto(user, string.Empty).Policy;
            // Never delete a user someone has enabled or made admin by hand in the meantime.
            if (policy.IsDisabled && !policy.IsAdministrator)
            {
                // Deleting an account also forgets its request, unless it's a denied one.
                request.Status = RequestStatus.Denied;
                _store.Update(request);
                try
                {
                    await _users.DeleteUserAsync(user.Id).ConfigureAwait(false);
                }
                catch
                {
                    request.Status = RequestStatus.Pending;
                    _store.Update(request);
                    throw;
                }
            }
        }

        request.Status = RequestStatus.Denied;
        request.DecidedUtc = DateTime.UtcNow;
        request.DecidedBy = decidedBy;
        request.DenyReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        _store.Update(request);
        _logger.LogInformation("Denied account request for {Username}", request.Username);

        if (c.EmailOnDeny)
        {
            await SendDecisionAsync(request, approved: false, fallbackBaseUrl, ct).ConfigureAwait(false);
        }

        return _store.Get(id)!;
    }

    public async Task<AccountRequest> RetrySeerrAsync(Guid id, CancellationToken ct)
    {
        var request = _store.Get(id) ?? throw new KeyNotFoundException("Request not found.");
        if (request.Status != RequestStatus.Approved)
        {
            throw new InvalidOperationException("Only approved requests get a Seerr account.");
        }

        await CreateSeerrAsync(request, ct).ConfigureAwait(false);
        return _store.Get(id)!;
    }

    public async Task<AccountRequest> ResendEmailAsync(Guid id, string fallbackBaseUrl, CancellationToken ct)
    {
        var request = _store.Get(id) ?? throw new KeyNotFoundException("Request not found.");
        if (request.Status == RequestStatus.Pending)
        {
            throw new InvalidOperationException("Approve or deny the request first.");
        }

        await SendDecisionAsync(request, request.Status == RequestStatus.Approved, fallbackBaseUrl, ct).ConfigureAwait(false);
        return _store.Get(id)!;
    }

    /// <summary>Deletes a finished request from the list (the Jellyfin account, if any, is kept).</summary>
    public bool Forget(Guid id)
    {
        var request = _store.Get(id) ?? throw new KeyNotFoundException("Request not found.");
        if (request.Status == RequestStatus.Pending)
        {
            throw new InvalidOperationException("Approve or deny the request first.");
        }

        return _store.Remove(id);
    }

    private const string PasswordResetPluginId = "74fd02ad-e01a-4833-b88b-d85d8cf59157";

    private bool PasswordResetInstalled() =>
        _plugins.Plugins.Any(p => p.Id == Guid.Parse(PasswordResetPluginId) && p.IsEnabledAndSupported);

    /// <summary>
    /// Fills a message. {passwordResetNote} becomes a short "forgot your password?" line with a link, but only when
    /// the Password Reset plugin is installed; otherwise it's removed.
    /// </summary>
    private string FillBody(string template, Dictionary<string, string> values, string baseUrl)
    {
        var note = string.Empty;
        if (PasswordResetInstalled())
        {
            var url = System.Net.WebUtility.HtmlEncode(baseUrl.TrimEnd('/') + "/PasswordReset/Forgot");
            note = $"<p style=\"margin:10px 0 0;color:#777;font-size:14px\">Forgot your password later? You can <a href=\"{url}\" style=\"color:{values["accentColor"]}\">reset it here</a>.</p>";
        }

        return Mailer.Fill(template, values, html: true).Replace("{passwordResetNote}", note, StringComparison.OrdinalIgnoreCase);
    }

    private string ServerName => string.IsNullOrWhiteSpace(_host.FriendlyName) ? "Jellyfin" : _host.FriendlyName;

    /// <summary>Sends the approval email, filled in with made-up details, so an admin can see how it looks.</summary>
    public Task SendSampleAsync(string to, string fallbackBaseUrl, CancellationToken ct)
    {
        var c = Config;
        var sample = new AccountRequest { FirstName = "Alex", LastName = "Morgan", Username = "alex", Email = to };
        var values = Placeholders(sample, fallbackBaseUrl);
        var subject = Mailer.Fill(c.ApproveSubject, values, html: false);
        var body = FillBody(c.ApproveBody, values, PublicBase(fallbackBaseUrl));
        return _mailer.SendAsync(c, to, subject, body, ServerName, PublicBase(fallbackBaseUrl), ct);
    }

    /// <summary>The approval or denial email with made-up details, from settings that may not be saved yet.</summary>
    public async Task<(string Subject, string Html)> PreviewAsync(PluginConfiguration c, bool approved, string fallbackBaseUrl, CancellationToken ct)
    {
        var configured = (c.PublicUrl ?? string.Empty).Trim().TrimEnd('/');
        var baseUrl = configured.Length > 0 ? configured : fallbackBaseUrl.TrimEnd('/');
        var sample = new AccountRequest { FirstName = "Alex", LastName = "Morgan", Username = "alex", Email = "alex@example.com", DenyReason = "This is where your reason goes." };
        var values = Placeholders(sample, fallbackBaseUrl);
        values["serverUrl"] = baseUrl;
        values["welcomeUrl"] = baseUrl + "/AccountRequests/Welcome";
        values["seerrUrl"] = (c.SeerrUrl ?? string.Empty).Trim().TrimEnd('/');
        values["accentColor"] = Mailer.Accent(c);
        var subject = Mailer.Fill(approved ? c.ApproveSubject : c.DenySubject, values, html: false);
        var body = FillBody(approved ? c.ApproveBody : c.DenyBody, values, baseUrl);
        return (subject, await _mailer.PreviewAsync(c, body, ServerName, ct).ConfigureAwait(false));
    }

    public Dictionary<string, string> Placeholders(AccountRequest r, string fallbackBaseUrl)
    {
        var baseUrl = PublicBase(fallbackBaseUrl);
        return new Dictionary<string, string>
        {
            ["firstName"] = r.FirstName,
            ["lastName"] = r.LastName,
            ["username"] = r.Username,
            ["email"] = r.Email,
            ["serverName"] = string.IsNullOrWhiteSpace(_host.FriendlyName) ? "Jellyfin" : _host.FriendlyName,
            ["serverUrl"] = baseUrl,
            ["welcomeUrl"] = baseUrl + "/AccountRequests/Welcome",
            ["seerrUrl"] = (Config.SeerrUrl ?? string.Empty).TrimEnd('/'),
            ["reason"] = r.DenyReason ?? string.Empty,
            ["accentColor"] = Mailer.Accent(Config)
        };
    }

    public static string PublicBase(string fallbackBaseUrl)
    {
        var configured = (Config.PublicUrl ?? string.Empty).Trim().TrimEnd('/');
        return configured.Length > 0 ? configured : fallbackBaseUrl.TrimEnd('/');
    }

    internal static void ApplyDefaults(UserPolicy policy, PluginConfiguration c)
    {
        policy.IsDisabled = false;
        policy.IsAdministrator = false;
        policy.IsHidden = c.HideFromLoginScreen;
        policy.EnableAllFolders = c.EnableAllFolders;
        policy.EnabledFolders = c.EnableAllFolders
            ? Array.Empty<Guid>()
            : c.EnabledFolders.Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToArray();
        policy.EnableContentDownloading = c.EnableContentDownloading;
        policy.EnableRemoteAccess = c.EnableRemoteAccess;
        policy.EnableLiveTvAccess = c.EnableLiveTvAccess;
        policy.EnableVideoPlaybackTranscoding = c.EnableVideoTranscoding;
        policy.EnableAudioPlaybackTranscoding = c.EnableAudioTranscoding;
        policy.EnablePublicSharing = c.EnablePublicSharing;
        policy.SyncPlayAccess = c.EnableSyncPlay
            ? Jellyfin.Database.Implementations.Enums.SyncPlayUserAccessType.CreateAndJoinGroups
            : Jellyfin.Database.Implementations.Enums.SyncPlayUserAccessType.None;
        policy.MaxActiveSessions = Math.Max(0, c.MaxActiveSessions);
        policy.RemoteClientBitrateLimit = Math.Max(0, c.RemoteBitrateLimitMbps) * 1_000_000;
        policy.InvalidLoginAttemptCount = 0;
    }

    private async Task CreateSeerrAsync(AccountRequest request, CancellationToken ct)
    {
        try
        {
            request.SeerrUserId = await _seerr.CreateUserAsync(Config, request.JellyfinUserId, request.Email, ct).ConfigureAwait(false);
            request.SeerrError = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Could not create the Seerr account for {Username}", request.Username);
            request.SeerrError = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach Seerr: " + ex.Message : ex.Message;
        }

        _store.Update(request);
    }

    private async Task SendDecisionAsync(AccountRequest request, bool approved, string fallbackBaseUrl, CancellationToken ct)
    {
        var c = Config;
        var values = Placeholders(request, fallbackBaseUrl);
        try
        {
            var subject = Mailer.Fill(approved ? c.ApproveSubject : c.DenySubject, values, html: false);
            var body = FillBody(approved ? c.ApproveBody : c.DenyBody, values, PublicBase(fallbackBaseUrl));
            await _mailer.SendAsync(c, request.Email, subject, body, ServerName, PublicBase(fallbackBaseUrl), ct).ConfigureAwait(false);
            request.EmailResult = "sent";
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not send the {Kind} email to {Username}", approved ? "approval" : "denial", request.Username);
            request.EmailResult = ex.Message;
        }

        _store.Update(request);
    }
}
