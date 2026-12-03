using System;
using SkyCD.App.InternetSources;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LinuxDirectSaveDragTests
{
    [Theory]
    [InlineData("file:///tmp/budget%20%231%3F.txt", "/tmp/budget #1?.txt")]
    [InlineData("file://localhost/tmp/local.txt", "/tmp/local.txt")]
    [InlineData("file://remote.invalid/tmp/remote.txt", null)]
    [InlineData("https://example.invalid/tmp/file.txt", null)]
    [InlineData("file:///tmp/dir/", null)]
    [InlineData("file:///tmp/file.txt?query", null)]
    [InlineData("file:///tmp/file%00.txt", null)]
    [InlineData("/tmp/file.txt", null)]
    public void DirectSaveOnlyAcceptsLocalFileDestinations(string value, string? expected)
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(expected, LinuxDirectSaveDrag.GetLocalPath(value));
        }
    }
}
