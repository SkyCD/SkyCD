using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Localization.AutomaticTranslation;
using SkyCD.UI.Localization;

namespace SkyCD.Core.Localization;

/// <summary>Resolves both host and qualified plugin translation keys for loss reports.</summary>
public sealed class HostDataLossTranslationService : ITranslationService
{
    public string Get(string key) => LocalizationService.Current.Get(key);
    public string Format(string key, params object[] arguments) => LocalizationService.Current.Format(key, arguments);
    public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators => [];
    public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => throw new NotSupportedException();
    public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
