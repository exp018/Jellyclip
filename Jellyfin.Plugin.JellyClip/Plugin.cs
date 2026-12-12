using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.JellyClip.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.JellyClip;

/// <summary>
/// JellyClip: create short, temporary clips of what you are watching.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "JellyClip";

    public override Guid Id => Guid.Parse("68d6abfa-11eb-4f9f-b204-6889bc708eab");

    public override string Description => "Crea clip al volo del contenuto che stai guardando. Le clip restano sul server per un tempo limitato.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        };
    }
}
