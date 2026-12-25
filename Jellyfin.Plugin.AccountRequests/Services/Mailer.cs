using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.AccountRequests.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>Sends the approval, denial and new-request emails over SMTP.</summary>
public class Mailer
{
    private const int MaxLogoBytes = 1_000_000;
    private const string LogoId = "serverlogo";

    private readonly ILogger<Mailer> _logger;
    private readonly IHttpClientFactory _httpFactory;
    private readonly LogoStore _logos;

    public Mailer(ILogger<Mailer> logger, IHttpClientFactory httpFactory, LogoStore logos)
    {
        _logger = logger;
        _httpFactory = httpFactory;
        _logos = logos;
    }

    /// <summary>The header colour: the saved one if it looks like a colour, otherwise the default green.</summary>
    public static string Accent(PluginConfiguration c)
    {
        if (UsesHub(c) && EmailHubBridge.AccentColor is { } shared)
        {
            return shared;
        }

        var v = (c.EmailAccentColor ?? string.Empty).Trim();
        return Regex.IsMatch(v, "^#[0-9a-fA-F]{3,8}$") ? v : "#096b48";
    }

    /// <summary>Whether messages go through the Email Hub plugin right now.</summary>
    public static bool UsesHub(PluginConfiguration c) => c.UseEmailHub && EmailHubBridge.IsReady;

    public static bool IsConfigured(PluginConfiguration c) =>
        UsesHub(c) || !string.IsNullOrWhiteSpace(c.SmtpHost) && !string.IsNullOrWhiteSpace(c.SmtpFromAddress);

    /// <summary>Fills {placeholders} in a template. Values are HTML-encoded unless the template is plain text.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values, bool html)
    {
        var result = template ?? string.Empty;
        foreach (var (key, value) in values)
        {
            result = result.Replace("{" + key + "}", html ? WebUtility.HtmlEncode(value) : value, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    /// <summary>The header background: the saved colour if it looks like one, otherwise the accent colour.</summary>
    public static string HeaderColor(PluginConfiguration c)
    {
        var v = (c.EmailHeaderColor ?? string.Empty).Trim();
        return Regex.IsMatch(v, "^#[0-9a-fA-F]{3,8}$") ? v : Accent(c);
    }

    private static bool IsLight(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length is 3 or 4)
        {
            h = string.Concat(h.Select(ch => new string(ch, 2)));
        }

        if (h.Length < 6)
        {
            return false;
        }

        double R(int i) => Convert.ToInt32(h.Substring(i, 2), 16);
        return (0.299 * R(0)) + (0.587 * R(2)) + (0.114 * R(4)) > 186;
    }

    /// <summary>Wraps a message in the email layout. <paramref name="logoSrc"/> is a cid: or http(s) address, or empty for a text header.</summary>
    public static string Layout(string body, string serverName, string accent, string headerColor, string logoSrc)
    {
        var name = WebUtility.HtmlEncode(serverName);
        var header = logoSrc.Length > 0
            ? $"<img src=\"{WebUtility.HtmlEncode(logoSrc)}\" alt=\"{name}\" height=\"88\" style=\"display:block;margin:0 auto;height:88px;max-width:80%;border:0\">"
            : $"<span style=\"font-size:24px;font-weight:700;color:{(IsLight(headerColor) ? "#111111" : "#ffffff")};letter-spacing:.01em\">{name}</span>";
        var footer = serverName.Trim().Equals("Jellyfin", StringComparison.OrdinalIgnoreCase)
            ? "Sent by this server's Account Requests plugin. Not affiliated with the official Jellyfin team."
            : $"Sent by {name}";
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"color-scheme\" content=\"light\"></head>"
            + "<body style=\"margin:0;padding:0;background:#eef1ef\">"
            + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#eef1ef\"><tr><td align=\"center\" style=\"padding:28px 12px\">"
            + "<table role=\"presentation\" width=\"560\" cellpadding=\"0\" cellspacing=\"0\" style=\"width:100%;max-width:560px;background:#ffffff;border-radius:18px;overflow:hidden;font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;font-size:16px;line-height:1.6;color:#222\">"
            + $"<tr><td align=\"center\" bgcolor=\"{headerColor}\" style=\"background:{headerColor};border-top:6px solid {accent};padding:28px 24px\">{header}</td></tr>"
            + $"<tr><td style=\"padding:34px 34px 30px\">{body}</td></tr>"
            + $"<tr><td align=\"center\" style=\"padding:16px 34px 26px;border-top:1px solid #edf0ee;font-size:12px;line-height:1.5;color:#8a8f8c\">{footer}</td></tr>"
            + "</table></td></tr></table></body></html>";
    }

    /// <summary>Fetches the logo so it can travel inside the email. Returns null if it can't be had or isn't a PNG, JPEG or GIF.</summary>
    private async Task<(byte[] Bytes, string Type)?> FetchLogoAsync(string url, CancellationToken ct)
    {
        try
        {
            using var client = _httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var type = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (type is not ("image/png" or "image/jpeg" or "image/gif") || resp.Content.Headers.ContentLength > MaxLogoBytes)
            {
                return null;
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return bytes.Length is > 0 and <= MaxLogoBytes ? (bytes, type) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException)
        {
            _logger.LogInformation("Couldn't load the email logo: {Message}", ex.Message);
            return null;
        }
    }

    /// <summary>The email as a web page, with the logo built in, for the preview on the settings page.</summary>
    public async Task<string> PreviewAsync(PluginConfiguration c, string htmlBody, string serverName, CancellationToken ct)
    {
        if (UsesHub(c))
        {
            return await EmailHubBridge.PreviewAsync(htmlBody, serverName, ct).ConfigureAwait(false);
        }

        var (html, logo) = await RenderAsync(c, htmlBody, serverName, ct).ConfigureAwait(false);
        return logo is { } f ? html.Replace("cid:" + LogoId, $"data:{f.Type};base64,{Convert.ToBase64String(f.Bytes)}", StringComparison.Ordinal) : html;
    }

    private async Task<(string Html, (byte[] Bytes, string Type)? Logo)> RenderAsync(PluginConfiguration c, string htmlBody, string serverName, CancellationToken ct)
    {
        if (!c.EmailStyled)
        {
            return ("<!DOCTYPE html><html><body style=\"font-family:sans-serif;line-height:1.5\">" + htmlBody + "</body></html>", null);
        }

        // The uploaded logo first, then the address, then just the server's name.
        var logo = _logos.Get();
        var url = (c.EmailLogoUrl ?? string.Empty).Trim();
        if (logo is null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            logo = await FetchLogoAsync(url, ct).ConfigureAwait(false);
        }

        return (Layout(htmlBody, serverName, Accent(c), HeaderColor(c), logo is null ? string.Empty : "cid:" + LogoId), logo);
    }

    public async Task SendAsync(PluginConfiguration c, string to, string subject, string htmlBody, string serverName, string baseUrl, CancellationToken ct)
    {
        if (UsesHub(c))
        {
            await EmailHubBridge.SendAsync(to, subject, htmlBody, serverName, ct).ConfigureAwait(false);
            _logger.LogInformation("Sent \"{Subject}\" email through Email Hub", subject);
            return;
        }

        if (!IsConfigured(c))
        {
            throw new InvalidOperationException(c.UseEmailHub
                ? "Email Hub isn't ready. Check that it's installed and its mail server is filled in."
                : "Email isn't set up. Fill in the SMTP server and From address.");
        }

        if (c.SmtpPort == 465)
        {
            // System.Net.Mail only does STARTTLS, not TLS-on-connect.
            throw new InvalidOperationException("Port 465 isn't supported. Use port 587 with \"Use TLS\" on (most providers offer it).");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(c.SmtpFromAddress.Trim(), string.IsNullOrWhiteSpace(c.SmtpFromName) ? null : c.SmtpFromName.Trim()),
            Subject = subject.ReplaceLineEndings(" "),
            IsBodyHtml = true
        };
        message.To.Add(new MailAddress(to));

        var (html, image) = await RenderAsync(c, htmlBody, serverName, ct).ConfigureAwait(false);
        var view = AlternateView.CreateAlternateViewFromString(html, null, MediaTypeNames.Text.Html);
        if (image is { } f)
        {
            view.LinkedResources.Add(new LinkedResource(new MemoryStream(f.Bytes), new ContentType(f.Type)) { ContentId = LogoId, TransferEncoding = TransferEncoding.Base64 });
        }

        message.AlternateViews.Add(view);

        using var client = new SmtpClient(c.SmtpHost.Trim(), c.SmtpPort <= 0 ? 587 : c.SmtpPort)
        {
            EnableSsl = c.SmtpUseTls,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 30000
        };
        if (!string.IsNullOrEmpty(c.SmtpUsername))
        {
            client.Credentials = new NetworkCredential(c.SmtpUsername, c.SmtpPassword);
        }

        await client.SendMailAsync(message, ct).ConfigureAwait(false);
        _logger.LogInformation("Sent \"{Subject}\" email", message.Subject);
    }
}
