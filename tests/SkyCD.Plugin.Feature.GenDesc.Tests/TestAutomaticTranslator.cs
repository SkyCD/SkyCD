using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

internal sealed class TestAutomaticTranslator(Func<string, string, string> translate) : ITranslationService
{
    internal const string Id = "test/translator";

    public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators => [];

    public void RegisterCatalog(EmbeddedTranslationCatalog catalog) { }

    public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Assert.Equal(Id, serviceId);
        Assert.Null(langFrom);
        return Task.FromResult(translate(text, langTo));
    }
}
