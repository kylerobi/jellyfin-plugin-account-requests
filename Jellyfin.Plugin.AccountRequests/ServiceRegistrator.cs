using Jellyfin.Data.Events.Users;
using Jellyfin.Plugin.AccountRequests.Data;
using Jellyfin.Plugin.AccountRequests.Services;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.AccountRequests;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<RequestStore>();
        serviceCollection.AddTransient<SameHostRedirects>();
        serviceCollection.AddHttpClient(SameHostRedirects.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SameHostRedirects>();
        serviceCollection.AddSingleton<SeerrClient>();
        serviceCollection.AddSingleton<Mailer>();
        serviceCollection.AddSingleton<SignupGuard>();
        serviceCollection.AddSingleton<Turnstile>();
        serviceCollection.AddSingleton<AccountService>();
        serviceCollection.AddSingleton<LogoStore>();
        serviceCollection.AddSingleton<LoginLink>();
        serviceCollection.AddSingleton<WebHooks>();
        serviceCollection.AddScoped<IEventConsumer<UserDeletedEventArgs>, DeletedUserConsumer>();
        serviceCollection.AddHostedService<DeletedUserCleanup>();
        serviceCollection.AddTransient<IStartupFilter, WebHooksStartupFilter>();
    }
}
