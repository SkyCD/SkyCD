using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Localization;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.Collections;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class ExceptionTranslationTests
{
    [Theory]
    [InlineData("lt-LT", "Nepavyko rasti nurodyto failo.")]
    [InlineData("fr-FR", "The requested file could not be found.")]
    public void CoreTranslationsUseRegionalAndEnglishFallback(string culture, string expected)
    {
        var localizer = CreateLocalizer(culture);
        var exception = new FileNotFoundException("OS diagnostic");

        Assert.Equal(expected, localizer.DescribeException(exception));
        Assert.Equal("OS diagnostic", exception.Message);
        Assert.Equal("Unknown failure", localizer.DescribeException(new InvalidOperationException("Unknown failure")));
    }

    [Theory]
    [InlineData("en", "A file or stream operation failed.")]
    [InlineData("lt", "Nepavyko atlikti operacijos su failu arba duomenų srautu.")]
    public void GenericPluginIoFailureUsesCoreWhenTheOwningCatalogHasNoMessage(string culture, string expected)
    {
        var localizer = CreateLocalizer(culture);
        var exception = new IOException("Private stream diagnostic");
        var failure = PluginFailure.Create(GetType(), "read", exception) with
        {
            PluginId = "sample.stream"
        };

        Assert.Equal("Private stream diagnostic", localizer.DescribeException(exception));
        Assert.Equal(expected, localizer.FindPluginFailureTranslation(failure));
        Assert.Equal("Private stream diagnostic", exception.Message);

        localizer.Register("plugins.sample.stream", _ => """
            exceptions:
              system:
                io:
                  io_exception: "The sample plugin failed to open the input stream."
            """);
        Assert.Equal("The sample plugin failed to open the input stream.", localizer.FindPluginFailureTranslation(failure));
    }

    [Fact]
    public void HostExceptionUsesItsFullNamespace()
    {
        var localizer = CreateLocalizer("lt");

        Assert.StartsWith("Išsaugota paieška sugadinta", localizer.DescribeException(new SavedSearchException()));
    }

    [Fact]
    public void TypedDetailsSurviveTranslationWithoutParsingDiagnosticText()
    {
        var localizer = CreateLocalizer("lt");
        var duplicate = new CollectionDuplicateNameException("Filmai");
        var scanFailure = new DirectoryToScanNotFoundException("/media/archive");

        Assert.Equal("Rinkinys „Filmai“ jau yra.", PresentationExceptionText.Describe(duplicate, localizer));
        Assert.Equal("Nurodyto aplanko „/media/archive“ nėra.", PresentationExceptionText.Describe(scanFailure, localizer));
        Assert.Equal("A collection named 'Filmai' already exists.", duplicate.Message);
    }

    [Fact]
    public async Task MenuFailureUsesOwningCatalogBeforeCoreAndKeepsUnknownFailuresGeneric()
    {
        var localizer = CreateLocalizer("lt");
        localizer.Register("plugins.sample.reader", culture => culture == "en" ? """
            exceptions:
              system:
                io:
                  file_not_found_exception: "Reader could not find {0}."
            """ : null);
        localizer.RegisterPluginNamespace("sample.reader", "plugins.sample.reader");

        async Task<string?> RunMenuAsync(Exception exception, string pluginId)
        {
            var manager = new MenuExtensionManager([new FaultingMenu(exception)],
                translateException: (_, failure) => localizer.FindExceptionTranslation(failure, pluginId));
            var result = await manager.ExecuteAsync("read", new MenuCommandContext(), Timeout.InfiniteTimeSpan);
            Assert.False(result.Success);
            return result.Error;
        }

        Assert.Equal("Reader could not find catalog.skycd.",
            await RunMenuAsync(new FileNotFoundException("OS diagnostic", "catalog.skycd"), "sample.reader"));
        Assert.Equal("Nepavyko rasti nurodyto failo.",
            await RunMenuAsync(new FileNotFoundException("OS diagnostic"), "sample.reader"));
        Assert.Equal("Nepavyko rasti failo „catalog.skycd“.",
            await RunMenuAsync(new FileNotFoundException("OS diagnostic", "catalog.skycd"), "other.reader"));
        Assert.Equal("The plugin command failed.",
            await RunMenuAsync(new InvalidOperationException("Plugin diagnostic"), "sample.reader"));
    }

    private static LocalizationService CreateLocalizer(string culture)
    {
        // Initialize this localizer without changing defaults for other tests.
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            return new LocalizationService();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    private sealed class FaultingMenu(Exception exception) : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() => [new("read", "Read", "Tools", 1)];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.FromException(exception);
    }
}
