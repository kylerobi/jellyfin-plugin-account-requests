using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Data;

/// <summary>
/// Keeps account requests in requests.json in the plugin's data folder. Small and rarely written, so a lock and a whole-file
/// rewrite is enough.
/// </summary>
public class RequestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _path;
    private readonly ILogger<RequestStore> _logger;
    private List<AccountRequest> _items;

    public RequestStore(IApplicationPaths paths, ILogger<RequestStore> logger)
    {
        _logger = logger;
        var dir = Path.Combine(paths.PluginConfigurationsPath, "AccountRequests");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "requests.json");
        _items = Load();
    }

    public List<AccountRequest> All()
    {
        lock (_lock)
        {
            return _items.Select(Clone).OrderByDescending(r => r.CreatedUtc).ToList();
        }
    }

    public AccountRequest? Get(Guid id)
    {
        lock (_lock)
        {
            var r = _items.FirstOrDefault(x => x.Id == id);
            return r is null ? null : Clone(r);
        }
    }

    public int PendingCount()
    {
        lock (_lock)
        {
            return _items.Count(x => x.Status == RequestStatus.Pending);
        }
    }

    public bool EmailInUse(string email)
    {
        lock (_lock)
        {
            return _items.Any(x => x.Status != RequestStatus.Denied && string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Add(AccountRequest request)
    {
        lock (_lock)
        {
            _items.Add(Clone(request));
            Save();
        }
    }

    public void Update(AccountRequest request)
    {
        lock (_lock)
        {
            var i = _items.FindIndex(x => x.Id == request.Id);
            if (i < 0)
            {
                throw new KeyNotFoundException("Request not found.");
            }

            _items[i] = Clone(request);
            Save();
        }
    }

    public bool Remove(Guid id)
    {
        lock (_lock)
        {
            var removed = _items.RemoveAll(x => x.Id == id) > 0;
            if (removed)
            {
                Save();
            }

            return removed;
        }
    }

    private static AccountRequest Clone(AccountRequest r) =>
        JsonSerializer.Deserialize<AccountRequest>(JsonSerializer.Serialize(r))!;

    private List<AccountRequest> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<List<AccountRequest>>(File.ReadAllText(_path)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogError(ex, "Could not read {Path}; starting with an empty request list", _path);
            try
            {
                File.Copy(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
            }
            catch (IOException)
            {
            }
        }

        return new();
    }

    private void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items, JsonOptions));
        File.Move(tmp, _path, true);
    }
}
