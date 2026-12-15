using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.AutoTranslation;

namespace SkyCD.Plugin.Sample.HostFixture;

public sealed class HostFixtureTranslator : IAutomaticTranslatorCapability
{
    public string Name => "Fixture translator";
    public byte[] Icon => [];
    public IReadOnlyList<AutomaticTranslationMethod> Methods => [new("fixture", Name)];

    public IReadOnlyList<string> GetConfiguredMethodIds(IReadOnlyDictionary<string, string?> settings) => ["fixture"];

    public Task<string> TranslateAsync(string methodId, IReadOnlyDictionary<string, string?> settings,
        string text, string? langFrom, string langTo, CancellationToken cancellationToken = default) =>
        Task.FromResult($"{text} ({langTo})");
}
