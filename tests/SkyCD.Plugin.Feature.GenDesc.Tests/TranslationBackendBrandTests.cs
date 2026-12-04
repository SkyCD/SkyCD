using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Feature.Translation.Configuration;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

/// <summary>
/// Issue #2420: each translation provider points at its owned brand artwork, while AI targets keep
/// the neutral glyph because the host cannot map a plugin-chosen target id to a provider brand.
/// </summary>
public sealed class TranslationBackendBrandTests
{
    [Theory]
    [InlineData("google", "googlecloud")]
    [InlineData("google-web", "google")]
    [InlineData("deepl-free", "deepl")]
    [InlineData("deepl-pro", "deepl")]
    [InlineData("azure", "microsoft")]
    public void KnownBackendsCarryTheirBrand(string id, string brand)
    {
        var backend = Assert.Single(TranslationBackend.All, candidate => candidate.Id == id);

        Assert.Equal(brand, backend.Brand);
    }

    [Fact]
    public void AiBackendFallsBackToTheGlyph()
    {
        var backend = TranslationBackend.FromSettings(new Dictionary<string, string?>
        {
            [TranslationBackend.Setting] = TranslationBackend.AiPrefix + "local"
        });

        Assert.Null(backend.Brand);
    }
}
