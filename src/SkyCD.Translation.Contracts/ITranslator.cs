using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Translation.Contracts;

/// <summary>Translates plain text using the backend selected in SkyCD's Translations settings.</summary>
public interface ITranslator : IPluginCapability
{
    public const string ProviderId = "skycd.translation";

    /// <summary>Translates values in input order to the target language code.</summary>
    /// <remarks>The configured backend may process the supplied values remotely.</remarks>
    Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken);
}
