using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PluginErrorReportTests
{
    [Fact]
    public async Task PackageContainsOnlyReviewedMetadataAndPersistsAnonymousIdentity()
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.Root;

        const string secret = "password=secret token=abcdef C:\\Users\\private /home/private account page";
        var failure = PluginFailure.Create(typeof(PluginErrorReportTests), "menu", new InvalidOperationException(secret));
        var report = PluginErrorReport.Create(failure, directory);
        var next = PluginErrorReport.Create(failure, directory);
        Assert.Equal(report.InstallationId, next.InstallationId);
        Assert.NotEqual(Guid.Empty, report.InstallationId);
        Assert.NotEqual(report.ReportId, next.ReportId);
        Assert.False(report.FollowFixes);
        Assert.DoesNotContain(secret, report.ToJson());
        Assert.DoesNotContain("private", report.ToJson());
        Assert.NotNull(failure.TranslationKey);
        Assert.DoesNotContain(failure.TranslationKey, report.ToJson());
        Assert.DoesNotContain(failure.TranslationKey, Uri.UnescapeDataString(report.ReviewUrl));
        Assert.Contains(failure.Fingerprint, Uri.UnescapeDataString(report.ReviewUrl));
        Assert.Contains(failure.Fingerprint, Uri.UnescapeDataString(report.FixesUrl));
        using var stream = new MemoryStream();
        await report.WritePackageAsync(stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = Assert.Single(archive.Entries);
        Assert.Equal("report.json", entry.FullName);
        using var reader = new StreamReader(entry.Open());
        Assert.Equal(report.ToJson(), await reader.ReadToEndAsync());
    }

    [Fact]
    public void FingerprintIgnoresSensitiveMessagesAndSeparatesOperations()
    {
        var first = PluginFailure.Create(GetType(), "menu", new InvalidOperationException("token=one"));
        var second = PluginFailure.Create(GetType(), "menu", new InvalidOperationException("token=two"));
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.NotEqual(first.Fingerprint, PluginFailure.Create(GetType(), "read", new InvalidOperationException()).Fingerprint);
        Assert.NotEqual(first.Fingerprint, PluginFailure.Create(GetType(), "menu", new IOException()).Fingerprint);
        Assert.Equal("plugin", PluginFailure.Create(GetType(), "secret path", new IOException()).Operation);
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("modal")]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("configure")]
    [InlineData("media")]
    [InlineData("media-settings")]
    [InlineData("media-target")]
    [InlineData("media-target-settings")]
    [InlineData("catalog")]
    [InlineData("import")]
    [InlineData("index")]
    [InlineData("assess")]
    [InlineData("options")]
    [InlineData("install")]
    [InlineData("uninstall")]
    [InlineData("online-metadata")]
    public void HostControlledOperations_ArePreservedInReports(string operation)
    {
        Assert.Equal(operation, PluginFailure.Create(GetType(), operation, new InvalidOperationException()).Operation);
    }
}
