using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.AccountRequests.Data;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequestStatus
{
    Pending,
    Approved,
    Denied
}

public class AccountRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The Jellyfin user made (disabled) when the request came in.</summary>
    public Guid JellyfinUserId { get; set; }

    public string Username { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public RequestStatus Status { get; set; } = RequestStatus.Pending;

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DecidedUtc { get; set; }

    public string? DecidedBy { get; set; }

    public string? DenyReason { get; set; }

    public string? RemoteAddress { get; set; }

    /// <summary>Seerr user id once the account was imported there.</summary>
    public int? SeerrUserId { get; set; }

    /// <summary>Last problem creating the Seerr account, if any.</summary>
    public string? SeerrError { get; set; }

    /// <summary>"sent", or the reason the decision email failed.</summary>
    public string? EmailResult { get; set; }
}
