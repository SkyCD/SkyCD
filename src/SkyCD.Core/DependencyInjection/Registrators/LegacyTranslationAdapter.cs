using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation.Provisioning;
using LegacyTranslator = SkyCD.Plugin.Feature.Translation.Contracts.ITranslator;

namespace SkyCD.Core.DependencyInjection.Registrators;

internal sealed class LegacyTranslationAdapter(LegacyTranslator translator) : ITranslator
{
    public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken) => translator.TranslateAsync(values, language, cancellationToken);
}
