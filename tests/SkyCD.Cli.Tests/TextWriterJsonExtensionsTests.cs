using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Cli.Extensions;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class TextWriterJsonExtensionsTests
{
    [Fact]
    public async Task WriteJsonAsync_WritesASingleParseableLine()
    {
        using var destination = new StringWriter();

        await destination.WriteJsonAsync(new { name = "catalog", count = 2 });

        var text = destination.ToString();
        Assert.EndsWith(destination.NewLine, text, System.StringComparison.Ordinal);
        using var document = JsonDocument.Parse(text);
        Assert.Equal("catalog", document.RootElement.GetProperty("name").GetString());
        Assert.Equal(2, document.RootElement.GetProperty("count").GetInt32());
    }
}
