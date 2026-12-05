using System;
using System.IO;
using SkyCD.Plugin.Filter.AiContent.Models;
using Xunit;

namespace SkyCD.Plugin.Filter.AiContent.Tests;

public class AiContentFilterEvaluatorTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Exclude screenshots", true)]
    public void IsPromptActive_DetectsEmptyPrompt(string? prompt, bool expected)
    {
        Assert.Equal(expected, AiContentFilterEvaluator.IsPromptActive(prompt));
    }

    [Fact]
    public void BuildInstructions_ContainsPromptAndVerdictContract()
    {
        var instructions = AiContentFilterEvaluator.BuildInstructions("Exclude screenshots");

        Assert.Contains("Exclude screenshots", instructions, StringComparison.Ordinal);
        Assert.Contains("EXCLUDE", instructions, StringComparison.Ordinal);
        Assert.Contains("INCLUDE", instructions, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("EXCLUDE", true, true)]
    [InlineData("exclude these files", true, true)]
    [InlineData("\"EXCLUDE\"", true, true)]
    [InlineData("YES", true, true)]
    [InlineData("Yes, this matches.", true, true)]
    [InlineData("INCLUDE", false, true)]
    [InlineData("include", false, true)]
    [InlineData("No match here", false, true)]
    [InlineData("KEEP", false, true)]
    [InlineData("maybe later", false, false)]
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    public void TryParseVerdict_MapsResponses(string? response, bool exclude, bool recognized)
    {
        var parsed = AiContentFilterEvaluator.TryParseVerdict(response, out var actualExclude);

        Assert.Equal(recognized, parsed);
        Assert.Equal(exclude, actualExclude);
    }

    [Fact]
    public void BuildInput_ContainsFileFacts()
    {
        var input = AiContentFilterEvaluator.BuildInput("photo.png", 42, "image/png", "a red square");

        Assert.Contains("photo.png", input, StringComparison.Ordinal);
        Assert.Contains("42", input, StringComparison.Ordinal);
        Assert.Contains("image/png", input, StringComparison.Ordinal);
        Assert.Contains("a red square", input, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadTextHead_ReturnsNullForMissingFile()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");

        Assert.Null(AiContentFilterEvaluator.ReadTextHead(missing));
    }

    [Fact]
    public void ReadTextHead_ReturnsNullForEmptyPath()
    {
        Assert.Null(AiContentFilterEvaluator.ReadTextHead(null));
        Assert.Null(AiContentFilterEvaluator.ReadTextHead("  "));
    }

    [Fact]
    public void ReadTextHead_ReadsTextAndRejectsBinary()
    {
        var textPath = WriteTempFile("hello filter");
        var binaryPath = WriteTempFile(new byte[] { 104, 105, 0, 1, 2 });

        try
        {
            Assert.Equal("hello filter", AiContentFilterEvaluator.ReadTextHead(textPath));
            Assert.Null(AiContentFilterEvaluator.ReadTextHead(binaryPath));
        }
        finally
        {
            File.Delete(textPath);
            File.Delete(binaryPath);
        }
    }

    private static string WriteTempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content);
        return path;
    }

    private static string WriteTempFile(byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, content);
        return path;
    }
}
