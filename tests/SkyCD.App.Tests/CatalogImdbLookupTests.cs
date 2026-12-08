using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogImdbLookupTests
{
    [Theory]
    [InlineData("ImdbId", "tt0133093")]
    [InlineData("ImdbId", "0133093")]
    [InlineData("ScannedImdbId", "133093")]
    public void CatalogPropertyBecomesAnSdkSourceIdentifier(string property, string id)
    {
        var entry = new CatalogDocument { Name = "The Matrix.mkv", Type = CatalogDocumentType.File };
        entry.Properties[property] = id;

        var request = CatalogImdbLookup.CreateRequest(entry, "The Matrix", "en", isVideo: true);

        Assert.NotNull(request);
        Assert.Equal(id, request.SourceIdentifiers!["imdb"]);
        Assert.Equal("The Matrix", request.Query);
        Assert.Null(request.Url);
    }
}
