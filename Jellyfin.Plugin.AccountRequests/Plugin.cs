using Jellyfin.Plugin.AccountRequests.Configuration;
using Jellyfin.Plugin.AccountRequests.Data;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.AccountRequests;

/// <summary>
/// Lets people request a Jellyfin account from the sign-in page. An administrator approves or denies each request.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "e7320961-a331-4df7-83c5-419a2475020b";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        PrivateFile.Restrict(ConfigurationFilePath);
    }

    public static Plugin? Instance { get; private set; }

    /// <summary>The settings hold the mail password and Seerr key, so keep the file private however it was created.</summary>
    public override void SaveConfiguration(PluginConfiguration config)
    {
        base.SaveConfiguration(config);
        PrivateFile.Restrict(ConfigurationFilePath);
    }

    public override string Name => "Account Requests";

    public override string Description => "Lets people request an account from the sign-in page. You approve or deny each request in the Dashboard.";

    public override Guid Id => Guid.Parse(PluginGuid);

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                DisplayName = "Account Requests",
                EmbeddedResourcePath = $"{GetType().Namespace}.Web.configPage.html",
                EnableInMainMenu = true,
                MenuIcon = "person_add"
            }
        };
    }
}
