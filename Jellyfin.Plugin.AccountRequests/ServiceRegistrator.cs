using Jellyfin.Plugin.AccountRequests.Data;
using Jellyfin.Plugin.AccountRequests.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.AccountRequests;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<RequestStore>();
        serviceCollection.AddSingleton<SeerrClient>();
        serviceCollection.AddSingleton<Mailer>();
        serviceCollection.AddSingleton<SignupGuard>();
        serviceCollection.AddSingleton<Turnstile>();
        serviceCollection.AddSingleton<AccountService>();
        serviceCollection.AddSingleton<LoginLink>();
    }
}
