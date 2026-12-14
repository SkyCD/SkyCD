using SkyCD.Plugin.Feature.Translation.Contracts;

namespace SkyCD.Plugin.Sample.HostFixture;

public sealed class HostFixtureTranslator : ITranslator
{
    public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken) =>
        Task.FromResult(values);
}
