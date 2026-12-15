using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

internal sealed class GenDescAutomaticTranslator(ITranslationService service, string serviceId) : ITranslator
{
    internal const string Setting = "automaticTranslator";

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken)
    {
        var translations = new string[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            translations[index] = await service.DoAutomaticTranslatationAsync(serviceId, values[index], language,
                cancellationToken).ConfigureAwait(false);
        }

        return translations;
    }
}
