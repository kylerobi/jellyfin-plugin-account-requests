using Jellyfin.Data.Events.Users;
using Jellyfin.Plugin.AccountRequests.Data;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Services;

/// <summary>Forgets what the plugin saved about someone when their Jellyfin account is deleted.</summary>
public class DeletedUserConsumer : IEventConsumer<UserDeletedEventArgs>
{
    private readonly RequestStore _store;

    public DeletedUserConsumer(RequestStore store)
    {
        _store = store;
    }

    public Task OnEvent(UserDeletedEventArgs eventArgs)
    {
        var id = eventArgs.Argument.Id;
        _store.RemoveWhere(x => x == id);
        return Task.CompletedTask;
    }
}

/// <summary>Catches up at startup with accounts that were deleted while the plugin wasn't running.</summary>
public class DeletedUserCleanup : IHostedService
{
    private readonly RequestStore _store;
    private readonly IUserManager _users;
    private readonly ILogger<DeletedUserCleanup> _logger;

    public DeletedUserCleanup(RequestStore store, IUserManager users, ILogger<DeletedUserCleanup> logger)
    {
        _store = store;
        _users = users;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // A server with no users at all is being set up or repaired, so nothing can be concluded from who is missing.
        var ids = _users.GetUsers().Select(u => u.Id).ToHashSet();
        if (ids.Count > 0)
        {
            var count = _store.RemoveWhere(id => !ids.Contains(id));
            if (count > 0)
            {
                _logger.LogInformation("Removed {Count} request(s) of people whose account was deleted", count);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
