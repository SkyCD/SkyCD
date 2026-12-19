using SkyCD.Core.Localization;
using SkyCD.TestSupport;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #1202: plugin failures name the plugin and collapse per fingerprint. A preview that
/// throws is still recorded so a failed refresh can keep the previous capture. An unavailable
/// decoder is a warning and does not run.
/// </summary>
public sealed class PluginFailureReportingTests
{
    [Fact]
    public void Create_NamesPluginAndTypesWithoutMessages()
    {
        var first = PluginFailure.Create(typeof(PluginFailureReportingTests), "media",
            new InvalidOperationException("secret detail"));
        var second = PluginFailure.Create(typeof(PluginFailureReportingTests), "media",
            new InvalidOperationException("other detail"));

        Assert.Equal("SkyCD.App.Tests", first.PluginId);
        Assert.Equal("InvalidOperationException", first.ExceptionType);
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Null(first.Reason);
        Assert.Null(first.ItemName);
        Assert.False(first.IsWarning);
    }

    [Fact]
    public void Publish_CarriesRoutingWithoutChangingFingerprint()
    {
        var received = new List<PluginFailure>();
        void Handler(PluginFailure failure) => received.Add(failure);
        PluginFailure.Reported += Handler;
        try
        {
            var exception = new FileNotFoundException("missing");
            PluginFailure.Publish(typeof(PluginFailureReportingTests), "media", exception,
                pluginId: "SkyCD.Plugin.Metadata.Video",
                reason: "poster decoder unavailable",
                itemName: "a.mp4");

            var failure = Assert.Single(received);
            Assert.Equal("SkyCD.Plugin.Metadata.Video", failure.PluginId);
            Assert.Equal("poster decoder unavailable", failure.Reason);
            Assert.Equal("a.mp4", failure.ItemName);
            Assert.Equal(PluginFailure.Create(typeof(PluginFailureReportingTests), "media", exception).Fingerprint,
                failure.Fingerprint);
        }
        finally
        {
            PluginFailure.Reported -= Handler;
        }
    }

    [Fact]
    public void ReportPluginFailure_NamesPluginAndCollapsesRepeats()
    {
        var vm = new AddingProgressDialogViewModel();
        var first = PluginFailure.Create(typeof(PluginFailureReportingTests), "media",
                new FileNotFoundException("missing"))
            with
        {
            PluginId = "SkyCD.Plugin.Metadata.Video",
            PluginName = "Video Metadata and Poster Frames",
            Reason = "poster decoder unavailable",
            ItemName = "a.mp4",
        };
        var second = first with { ItemName = "b.mp4" };

        vm.ReportPluginFailure(first);
        vm.ReportPluginFailure(second);

        var entry = Assert.Single(vm.LogEntries);
        var text = vm.GetFullLogText();
        Assert.Contains("SkyCD.Plugin.Metadata.Video", text, StringComparison.Ordinal);
        Assert.Contains("Video Metadata and Poster Frames", text, StringComparison.Ordinal);
        Assert.Contains("FileNotFoundException", text, StringComparison.Ordinal);
        var coreText = LocalizationService.Current.DescribeException(new FileNotFoundException());
        Assert.Contains(coreText, entry.DisplayText, StringComparison.Ordinal);
        Assert.Contains("×2", entry.DisplayText, StringComparison.Ordinal);
        Assert.Contains("a.mp4", entry.DisplayText, StringComparison.Ordinal);
        Assert.Contains("b.mp4", entry.DisplayText, StringComparison.Ordinal);
        Assert.Contains(first.Fingerprint, text, StringComparison.Ordinal);
        Assert.Equal(1, vm.ErrorCount);
    }

    [Fact]
    public void ReportPluginFailure_UsesOwningCatalogBeforeCore()
    {
        const string pluginId = "sample.failure-reporting";
        const string catalog = "plugins.sample.failure-reporting.translations";
        const string translatedMessage = "The reader could not find the catalog.";
        var localizer = LocalizationService.Current;
        localizer.RegisterPluginNamespace(pluginId, catalog);
        localizer.Register(catalog, culture => culture == "en" ? """
            exceptions:
              system:
                io:
                  file_not_found_exception: "The reader could not find the catalog."
            """ : null);
        try
        {
            var vm = new AddingProgressDialogViewModel();
            var failure = PluginFailure.Create(GetType(), "read", new FileNotFoundException("private catalog path")) with
            {
                PluginId = pluginId
            };

            vm.ReportPluginFailure(failure);

            var entry = Assert.Single(vm.LogEntries);
            Assert.Contains(translatedMessage, entry.DisplayText, StringComparison.Ordinal);
            Assert.DoesNotContain("private catalog path", vm.GetFullLogText(), StringComparison.Ordinal);
        }
        finally
        {
            localizer.Unregister(catalog);
        }
    }

    [Fact]
    public void ReportPluginFailure_FormatsSafeArgumentsAndGroupsMatchingMessages()
    {
        const string pluginId = "sample.failure-arguments";
        const string catalog = "plugins.sample.failure-arguments";
        var localizer = LocalizationService.Current;
        localizer.Register(catalog, culture => culture == "en" ? """
            exceptions:
              sky_cd:
                app:
                  tests:
                    plugin_failure_reporting_tests:
                      catalog_limit_exception: "{0} is limited to {1} entries."
            """ : null);
        try
        {
            var vm = new AddingProgressDialogViewModel();
            var exception = new CatalogLimitException("Catalog A", 42);
            Assert.Equal("Catalog A is limited to 42 entries.", localizer.FindExceptionTranslation(exception, pluginId));
            var catalogA = PluginFailure.Create(GetType(), "read", exception) with
            {
                PluginId = pluginId
            };
            var catalogB = PluginFailure.Create(GetType(), "read", new CatalogLimitException("Catalog B", 10)) with
            {
                PluginId = pluginId
            };
            Assert.Equal(catalogA.Fingerprint, catalogB.Fingerprint);

            vm.ReportPluginFailure(catalogA);
            vm.ReportPluginFailure(catalogA);
            vm.ReportPluginFailure(catalogB);

            Assert.Collection(vm.LogEntries,
                first =>
                {
                    Assert.Contains("Catalog A is limited to 42 entries.", first.DisplayText, StringComparison.Ordinal);
                    Assert.Contains("×2", first.DisplayText, StringComparison.Ordinal);
                },
                second => Assert.Contains("Catalog B is limited to 10 entries.", second.DisplayText, StringComparison.Ordinal));
            Assert.DoesNotContain("private diagnostic", vm.GetFullLogText(), StringComparison.Ordinal);

            var fallback = new AddingProgressDialogViewModel();
            fallback.ReportPluginFailure(catalogA with { PluginId = "missing.catalog" });
            var entry = Assert.Single(fallback.LogEntries);
            Assert.Contains(nameof(CatalogLimitException), entry.DisplayText, StringComparison.Ordinal);
            Assert.DoesNotContain("Catalog A", entry.DisplayText, StringComparison.Ordinal);
        }
        finally
        {
            localizer.Unregister(catalog);
        }
    }

    [Fact]
    public void ReportPluginFailure_WarningRendersWarningLevel()
    {
        var vm = new AddingProgressDialogViewModel();
        var failure = PluginFailure.Create(typeof(PluginFailureReportingTests), "media",
                new InvalidOperationException("unavailable"))
            with
        {
            PluginId = "SkyCD.Plugin.Metadata.Video",
            PluginName = "Video Metadata and Poster Frames",
            Reason = "poster decoder unavailable",
            ItemName = "a.mp4",
            IsWarning = true,
        };

        vm.ReportPluginFailure(failure);
        vm.ReportPluginFailure(failure with { ItemName = "b.mp4" });

        var entry = Assert.Single(vm.LogEntries);
        Assert.Equal(OperationLogLevel.Warning, entry.Level);
        Assert.Equal(1, vm.WarningCount);
        Assert.Equal(0, vm.ErrorCount);
        Assert.Contains("SkyCD.Plugin.Metadata.Video", entry.DisplayText, StringComparison.Ordinal);
        Assert.Contains("poster decoder unavailable", entry.DisplayText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThrowingPreview_RecordsTheFailureAndNamesThePlugin()
    {
        var received = new List<PluginFailure>();
        void Handler(PluginFailure failure) => received.Add(failure);
        PluginFailure.Reported += Handler;
        try
        {
            var manager = new MediaExtensionManager(
                [new MediaProvider("test.preview", "1.0", new ThrowingPreviewCapability())]);

            using var input = new MetadataGatheringInput { FileName = "source.mp4", MimeType = "video/mp4" };
            var results = await manager.ProcessAsync(
                MetadataTarget.Text("source.mp4"), input,
                _ => Task.FromResult<Stream>(new MemoryStream(new byte[10])));

            var failed = Assert.Single(results, static result => result.Failed);
            Assert.Equal("test.preview", failed.PluginId);
            var failure = Assert.Single(received, f => f.PluginId == "test.preview");
            Assert.Equal("InvalidOperationException", failure.ExceptionType);
            Assert.Contains("preview failure", failure.Reason ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            PluginFailure.Reported -= Handler;
        }
    }

    [Fact]
    public async Task ThrowingMetadata_StillFailsEntry()
    {
        var manager = new MediaExtensionManager(
            [new MediaProvider("test.metadata", "1.0", new ThrowingMetadataCapability())]);

        using var input = new MetadataGatheringInput { FileName = "source.mp3", MimeType = "audio/mpeg" };
        var results = await manager.ProcessAsync(
            MetadataTarget.Text("source.mp3"), input,
            _ => Task.FromResult<Stream>(new MemoryStream(new byte[10])));

        var failed = Assert.Single(results, static result => result.Failed);
        Assert.Equal("test.metadata", failed.PluginId);
    }

    [Fact]
    public async Task UnavailablePreview_SkippedWithWarningAndStoredEntry()
    {
        var received = new List<PluginFailure>();
        void Handler(PluginFailure failure) => received.Add(failure);
        PluginFailure.Reported += Handler;
        try
        {
            var manager = new MediaExtensionManager(
                [new MediaProvider("test.poster", "1.0", new UnavailablePreviewCapability())]);

            using var input = new MetadataGatheringInput
            {
                FileName = "clip.mp4",
                Path = Path.Combine("Videos", "clip.mp4"),
                MimeType = "video/mp4"
            };
            var results = await manager.ProcessAsync(
                MetadataTarget.Text("clip.mp4"), input,
                _ => Task.FromResult<Stream>(new MemoryStream(new byte[10])));

            Assert.Empty(results);
            var failure = Assert.Single(received);
            Assert.True(failure.IsWarning);
            Assert.Equal("test.poster", failure.PluginId);
            Assert.Equal("poster decoder unavailable", failure.Reason);
            Assert.Equal("clip.mp4", failure.ItemName);
        }
        finally
        {
            PluginFailure.Reported -= Handler;
        }
    }

    private sealed class CatalogLimitException(string displayName, int limit)
        : Exception("private diagnostic"), IExceptionTranslationArguments
    {
        public IReadOnlyList<object> TranslationArguments { get; } = [displayName, limit];
    }

    private sealed class ThrowingPreviewCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.preview", 1) { Extensions = [".mp4"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) => throw new InvalidOperationException("preview failure");
    }

    private sealed class ThrowingMetadataCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.metadata", 1) { Extensions = [".mp3"], ContentTypes = ["audio/mpeg"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) => throw new InvalidOperationException("metadata failure");
    }

    private sealed class UnavailablePreviewCapability : FixtureFileGatherer, IMediaPreviewAvailability
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.poster", 1) { Extensions = [".mp4"] };

        public string? PreviewUnavailableReason => "poster decoder unavailable";

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("must be skipped before running");
    }
}
