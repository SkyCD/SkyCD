using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Sample.HostFixture;

public sealed class HostFixtureTranslator : IAutomaticTranslatorCapability
{
    public string Name => "Fixture translator";
    public byte[] Icon => [];
    public IReadOnlyList<AutomaticTranslationMethod> Methods => [new("fixture", Name)];

    public IReadOnlyList<string> GetConfiguredMethodIds(IReadOnlyDictionary<string, string?> settings) => ["fixture"];

    public Task<PluginConfigurationPage?> GetFormFieldsAsync(string methodId,
        IReadOnlyDictionary<string, string?> settings, CancellationToken cancellationToken = default) =>
        Task.FromResult<PluginConfigurationPage?>(null);

    public Task<string> TranslateAsync(string methodId, IReadOnlyDictionary<string, string?> settings,
        string text, string? langFrom, string langTo, CancellationToken cancellationToken = default) =>
        Task.FromResult($"{text} ({langTo})");
}
