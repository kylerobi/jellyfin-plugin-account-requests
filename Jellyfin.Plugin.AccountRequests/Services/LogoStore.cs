using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>Keeps the logo an administrator uploaded. It goes in the email header.</summary>
public class LogoStore
{
    public const int MaxBytes = 1_000_000;

    private readonly string _path;
    private readonly string _typePath;
    private readonly object _lock = new();

    public LogoStore(IApplicationPaths paths)
    {
        var dir = Path.Combine(paths.PluginConfigurationsPath, "AccountRequests");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "logo.bin");
        _typePath = Path.Combine(dir, "logo.type");
    }

    /// <summary>The PNG, JPEG or GIF type of the bytes, going by their first bytes (not what the sender claims), or null.</summary>
    public static string? Sniff(ReadOnlySpan<byte> b)
    {
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
        {
            return "image/png";
        }

        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (b.Length > 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'8')
        {
            return "image/gif";
        }

        return null;
    }

    public (byte[] Bytes, string Type)? Get()
    {
        lock (_lock)
        {
            if (!File.Exists(_path) || !File.Exists(_typePath))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(_path);
            var type = File.ReadAllText(_typePath).Trim();
            return bytes.Length > 0 && type.StartsWith("image/", StringComparison.Ordinal) ? (bytes, type) : null;
        }
    }

    public void Save(byte[] bytes, string type)
    {
        lock (_lock)
        {
            File.WriteAllBytes(_path, bytes);
            File.WriteAllText(_typePath, type);
        }
    }

    public void Delete()
    {
        lock (_lock)
        {
            File.Delete(_path);
            File.Delete(_typePath);
        }
    }
}
