using System.Collections.Generic;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.UI.Capture;

public interface ISourceFactoryFolderHost
{
    const string ConfigurationPrefix = "Source factory: ";
    const string LocalizationValuePrefix = "i18n:";

    Task SetSourceFolderConfigurationAsync(SourceConfiguration source, string? parentId,
        IReadOnlyDictionary<string, string> configuration);
}
