using System.Text.RegularExpressions;
using Jellyfin.Plugin.AccountRequests.Configuration;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>
/// Checks sign-up details and limits how often one address can send requests. The sign-up page runs the same name and email
/// checks in the browser; these are the ones that count.
/// </summary>
public partial class SignupGuard
{
    // Placeholder and joke names people type instead of their own.
    private static readonly HashSet<string> BlockedFullNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "john doe", "jane doe", "john roe", "jane roe", "richard roe", "baby doe", "johnny doe", "jon doe", "jayne doe",
        "joe bloggs", "joe schmoe", "joe shmoe", "john q public", "john public", "first last", "firstname lastname",
        "test user", "test test", "foo bar", "mickey mouse", "donald duck", "john smith test", "user name", "your name",
        "no name", "real name", "fake name"
    };

    // Words that are never a real first or last name on their own.
    private static readonly HashSet<string> BlockedNameWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "test", "tester", "testing", "asdf", "asdfg", "asdfgh", "qwerty", "qwer", "zxcv", "abc", "abcd", "xyz", "foo", "bar",
        "baz", "name", "first", "last", "firstname", "lastname", "surname", "user", "username", "admin", "administrator",
        "root", "none", "null", "nil", "na", "n/a", "anonymous", "anon", "unknown", "fake", "nobody", "someone", "somebody",
        "me", "myself", "guest", "demo", "sample", "example", "lol", "idk", "nope", "blah", "jellyfin"
    };

    // Throwaway inboxes and reserved example domains.
    private static readonly HashSet<string> BlockedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "example.com", "example.net", "example.org", "test.com", "test.net", "test.org", "domain.com", "email.test",
        "mailinator.com", "guerrillamail.com", "guerrillamail.net", "sharklasers.com", "grr.la", "10minutemail.com",
        "10minutemail.net", "tempmail.com", "temp-mail.org", "tempmail.net", "tempail.com", "yopmail.com", "yopmail.net",
        "trashmail.com", "trashmail.de", "getnada.com", "nada.email", "dispostable.com", "maildrop.cc", "throwawaymail.com",
        "fakeinbox.com", "mintemail.com", "mohmal.com", "emailondeck.com", "burnermail.io", "mailnesia.com", "spamgourmet.com",
        "mytemp.email", "tempr.email", "discard.email", "moakt.com", "inboxkitten.com", "mail.tm", "emailfake.com",
        "fakemail.net", "luxusmail.org", "33mail.com"
    };

    private static readonly HashSet<string> BlockedEmailUsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "test", "testing", "tester", "asdf", "qwerty", "fake", "none", "null", "noreply", "no-reply", "donotreply",
        "johndoe", "john.doe", "janedoe", "jane.doe", "john_doe", "jane_doe", "example", "email", "user", "abc", "xyz"
    };

    private readonly Dictionary<string, List<DateTime>> _recent = new();
    private readonly object _lock = new();

    public static IReadOnlyCollection<string> DefaultBlockedFullNames => BlockedFullNames;

    public static IReadOnlyCollection<string> DefaultBlockedNameWords => BlockedNameWords;

    public static IReadOnlyCollection<string> DefaultBlockedDomains => BlockedDomains;

    public static IReadOnlyCollection<string> DefaultBlockedEmailUsers => BlockedEmailUsers;

    /// <summary>Returns a message for the person, or null if the name is fine.</summary>
    public static string? CheckName(string first, string last, PluginConfiguration config)
    {
        foreach (var (value, label) in new[] { (first, "first name"), (last, "last name") })
        {
            if (value.Length < 2)
            {
                return $"Please enter your real {label}.";
            }

            if (value.Length > 50)
            {
                return $"Your {label} is too long.";
            }

            if (!NameRegex().IsMatch(value))
            {
                return $"Your {label} can only contain letters, spaces, hyphens, apostrophes and full stops.";
            }

            var letters = value.Where(char.IsLetter).Select(char.ToLowerInvariant).ToList();
            if (letters.Count < 2 || letters.Distinct().Count() == 1)
            {
                return $"Please enter your real {label}.";
            }

            if (BlockedNameWords.Contains(value) || ExtraList(config.BlockedNames).Contains(value.ToLowerInvariant()))
            {
                return $"Please enter your real {label}.";
            }
        }

        var full = Collapse(first + " " + last);
        if (BlockedFullNames.Contains(full) || ExtraList(config.BlockedNames).Contains(full.ToLowerInvariant()))
        {
            return "Please enter your real name.";
        }

        return null;
    }

    /// <summary>Returns a message for the person, or null if the email address is fine.</summary>
    public static string? CheckEmail(string email, PluginConfiguration config)
    {
        if (email.Length > 254 || !EmailRegex().IsMatch(email) || email.Contains("..", StringComparison.Ordinal))
        {
            return "Please enter a valid email address.";
        }

        var at = email.LastIndexOf('@');
        var user = email[..at];
        var domain = email[(at + 1)..].ToLowerInvariant();

        var allowed = ExtraList(config.AllowedEmailDomains);
        if (allowed.Count > 0 && !allowed.Contains(domain))
        {
            return "Email addresses from that domain aren't accepted here.";
        }

        if (BlockedDomains.Contains(domain) || ExtraList(config.BlockedEmailDomains).Contains(domain))
        {
            return "Please use your own email address, not a throwaway or example one.";
        }

        if (BlockedEmailUsers.Contains(user))
        {
            return "Please use your own email address.";
        }

        return null;
    }

    /// <summary>Returns a message for the person, or null if the username is fine. Doesn't check whether it's taken.</summary>
    public static string? CheckUsername(string username)
    {
        if (username.Length < 2 || username.Length > 64)
        {
            return "Usernames need to be between 2 and 64 characters.";
        }

        if (!UsernameRegex().IsMatch(username))
        {
            return "Usernames can use letters, numbers, spaces and - ' . _ @ + (no spaces at the start or end).";
        }

        return null;
    }

    public static string? CheckPassword(string password, string confirm, string username, PluginConfiguration config)
    {
        var min = Math.Max(1, config.MinPasswordLength);
        if (password.Length < min)
        {
            return $"Your password needs at least {min} characters.";
        }

        if (password.Length > 256)
        {
            return "Your password is too long.";
        }

        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            return "The two passwords don't match.";
        }

        if (string.Equals(password, username, StringComparison.OrdinalIgnoreCase))
        {
            return "Your password can't be the same as your username.";
        }

        return null;
    }

    /// <summary>Counts a request from this address; false if it has sent too many in the last hour.</summary>
    public bool TryCount(string address, int perHour)
    {
        if (perHour <= 0)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        lock (_lock)
        {
            foreach (var key in _recent.Keys.ToList())
            {
                _recent[key].RemoveAll(t => now - t > TimeSpan.FromHours(1));
                if (_recent[key].Count == 0)
                {
                    _recent.Remove(key);
                }
            }

            if (!_recent.TryGetValue(address, out var list))
            {
                list = new List<DateTime>();
                _recent[address] = list;
            }

            if (list.Count >= perHour)
            {
                return false;
            }

            list.Add(now);
            return true;
        }
    }

    public static string Collapse(string s) => SpaceRegex().Replace(s.Trim(), " ");

    private static HashSet<string> ExtraList(string text) =>
        new((text ?? string.Empty).Split('\n', ',').Select(x => Collapse(x).TrimStart('@').ToLowerInvariant()).Where(x => x.Length > 0));

    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} '’.\-]*$")]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"^[A-Za-z0-9._%+'\-]+@[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?)*\.[A-Za-z]{2,}$")]
    private static partial Regex EmailRegex();

    // Same characters Jellyfin itself allows in usernames.
    [GeneratedRegex(@"^(?!\s)[\w\ \-'._@+]+(?<!\s)$")]
    private static partial Regex UsernameRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();
}
