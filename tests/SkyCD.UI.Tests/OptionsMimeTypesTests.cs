using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsMimeTypesTests
{
    [AvaloniaFact]
    public void DisplaysPublicAndPluginTypesAndFiltersByExtension()
    {
        var registry = new MimeTypeRegistry();
        Assert.All(registry.GetMimeTypes(), row => Assert.NotEmpty(row.Extensions));
        registry.Refresh([new TestFileReader(), new TestFileReader(withExtension: false)]);
        var types = registry.GetMimeTypes();
        Assert.Contains(types, row => row.MimeType == "image/jpeg" && row.Extensions.Contains(".jpeg"));
        Assert.Contains(types, row => row.MimeType == "application/a2l" && row.Extensions.Contains(".a2l"));
        Assert.Contains(types, row => row.MimeType == "application/vnd.skycd.test" && row.Extensions.SequenceEqual([".scdmeta"]));
        Assert.DoesNotContain(types, row => row.MimeType.Contains('*'));
        Assert.Equal(types.Count, types.Select(row => row.MimeType).Distinct().Count());

        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(registry);
        Assert.DoesNotContain(types, row => row.MimeType == "application/at+jwt");
        Assert.DoesNotContain(model.FilteredMimeTypes, row => row.MimeType == "application/vnd.skycd.extensionless");
        model.RestoreSettingCategory("mime-types");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            model.MimeTypeFilter = ".SCDMETA";
            window.UpdateLayout();
            Assert.True(model.ShowMimeTypesSection);
            Assert.False(model.ShowNoSearchResults);
            var visibleText = window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible).Select(text => text.Text).ToArray();
            Assert.Contains("application/vnd.skycd.test", visibleText);
            Assert.Contains(".scdmeta", visibleText);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void ExtensionLookupUsesBundledMimeTables()
    {
        Assert.Equal("image/png", FileMimeTypeResolver.FromExtension("PNG"));
        Assert.Equal("application/pdf", FileMimeTypeResolver.FromExtension(".pdf"));
        Assert.Equal("application/x-msdos-program", FileMimeTypeResolver.FromExtension(".exe"));
        Assert.Null(FileMimeTypeResolver.FromExtension(".not-a-real-extension"));
    }

    [Fact]
    public void MappingChangesAreStagedUntilSavedAndCanBeReset()
    {
        var registry = new MimeTypeRegistry();
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(registry);
        model.BeginAddMimeMappingCommand.Execute(null);
        model.NewMimeType = "APPLICATION/VND.SKYCD.CUSTOM";
        model.NewMimeExtensions = ".one, TWO, .one";
        model.ApplyMimeMappingCommand.Execute(null);
        Assert.NotNull(model.SelectedMimeType);
        Assert.DoesNotContain(registry.GetMimeTypes(), row => row.MimeType == "application/vnd.skycd.custom");
        registry.SetOverrides(model.GetMimeTypeOverrides());
        Assert.Equal("application/vnd.skycd.custom", registry.ResolveExtension(".two"));

        model.SelectedMimeType = model.FilteredMimeTypes.Single(row => row.MimeType == "image/jpeg");
        model.RemoveMimeMappingCommand.Execute(null);
        Assert.DoesNotContain(model.FilteredMimeTypes, row => row.MimeType == "image/jpeg");
        model.ResetMimeMappingsCommand.Execute(null);
        Assert.Empty(model.GetMimeTypeOverrides());
        Assert.Contains(model.FilteredMimeTypes, row => row.MimeType == "image/jpeg");
    }

    private sealed class TestFileReader(bool withExtension = true) : IFileReader
    {
        public FileFormatDescriptor SupportedFormat => new("test", "Test",
            withExtension ? ["SCDMETA", ".scdmeta", "*"] : [],
            withExtension ? ["APPLICATION/VND.SKYCD.TEST", "video/*"] : ["application/vnd.skycd.extensionless"], true, false);

        public FileReadResult ReadAsync(string sourcePath,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
