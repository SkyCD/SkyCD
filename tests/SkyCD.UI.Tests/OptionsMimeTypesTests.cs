using SkyCD.Core.Media;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.Database.MimeTypes;
using SkyCD.SDK.Database.Catalog;
using SkyCD.Documents;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsMimeTypesTests
{
    [AvaloniaFact]
    public void DisplaysPublicAndPluginTypesAndFiltersByExtension()
    {
        var registry = new MimeTypeRegistry();
        Assert.All<MimeTypeMapping>(registry, row => Assert.NotEmpty(row.Extensions));
        registry.Refresh([new TestFileReader(), new TestFileReader(withExtension: false)]);
        IQueryable<MimeTypeMapping> types = registry;
        Assert.Contains(types, row => row.MimeType == "image/jpeg" && row.Extensions.Contains(".jpeg"));
        Assert.Contains(types, row => row.MimeType == "application/epub+zip" && row.Extensions.Contains(".epub"));
        Assert.Contains(types, row => row.MimeType == "application/vnd.skycd.test" && row.Extensions.SequenceEqual([".scdmeta"]));
        Assert.DoesNotContain(types, row => row.MimeType.Contains('*'));
        Assert.Equal(registry.Count, types.Select(row => row.Id).Distinct().Count());

        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(registry);
        Assert.DoesNotContain(types, row => row.Id == "application/at+jwt");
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
    public void MimeTypeCollectionQueriesAndDictionaryViewsUseSharedIdentifiers()
    {
        var registry = new MimeTypeRegistry();
        IMimeTypeCollection collection = registry;
        var dictionary = collection.AsDictionary();
        var changes = new List<MimeTypeMapping>();
        collection.Changed += (_, model) => changes.Add(model);

        Assert.True(collection.IsReadOnly);
        Assert.Equal("image/jpeg", collection["IMAGE/JPEG"]?.MimeType);
        Assert.Contains(".jpeg", collection.FindById("image/jpeg")!.Extensions);
        Assert.True(dictionary.ContainsKey("image/jpeg"));
        Assert.Contains(".jpeg", dictionary["IMAGE/JPEG"]);
        Assert.False(dictionary.TryGetValue("application/vnd.skycd.test", out _));
        Assert.Null(collection.FindById("application/vnd.skycd.test"));
        Assert.Throws<KeyNotFoundException>(() => dictionary["application/vnd.skycd.test"]);

        using var previous = collection.GetEnumerator();
        registry.Refresh([new TestFileReader()]);
        var added = Assert.Single(changes);
        Assert.Equal("application/vnd.skycd.test", added.Id);
        Assert.Equal(added.MimeType, added.Id);
        Assert.Equal([".scdmeta"], added.Extensions);
        Assert.Equal(added.Id, Assert.Single(collection.Where(row => row.Extensions.Contains(".scdmeta"))
            .Select(row => row.Id).ToArray()));
        while (previous.MoveNext())
        {
            Assert.NotEqual(added.Id, previous.Current.Id);
        }

        Assert.Throws<NotSupportedException>(() => ((IList<string>)added.Extensions)[0] = ".modified");
        Assert.False(dictionary.ContainsKey(added.Id));
        dictionary = collection.AsDictionary();
        dictionary[added.Id][0] = ".modified";
        Assert.True(dictionary.TryGetValue(added.Id, out var fromLookup));
        fromLookup![0] = ".modified";
        dictionary.Single(row => row.Key == added.Id).Value[0] = ".modified";
        foreach (var values in dictionary.Values)
        {
            if (values.Length > 0) values[0] = ".modified";
        }
        Assert.Equal([".scdmeta"], collection[added.Id]!.Extensions);

        registry.Refresh([new TestFileReader()]);
        Assert.Single(changes);
        registry.SetOverrides([new MimeTypeMappingDocument { MimeType = added.Id, Extensions = [".changed"] }]);
        Assert.Equal([".changed"], changes[1].Extensions);
        registry.SetOverrides([new MimeTypeMappingDocument { MimeType = added.Id, Extensions = [] }]);
        Assert.Null(collection[added.Id]);
        Assert.False(collection.AsDictionary().ContainsKey(added.Id));
        Assert.Equal([".changed"], changes[2].Extensions);
        Assert.Equal(3, changes.Count);
    }

    [Fact]
    public void ExtensionLookupUsesBundledMimeTables()
    {
        Assert.Equal("image/png", MimeTypeRegistry.ResolveBundledExtension("PNG"));
        Assert.Equal("application/pdf", MimeTypeRegistry.ResolveBundledExtension(".pdf"));
        Assert.Equal("application/x-msdos-program", MimeTypeRegistry.ResolveBundledExtension(".exe"));
        Assert.Null(MimeTypeRegistry.ResolveBundledExtension(".not-a-real-extension"));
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
        Assert.DoesNotContain<MimeTypeMapping>(registry, row => row.Id == "application/vnd.skycd.custom");
        registry.SetOverrides(model.GetMimeTypeOverrides());
        Assert.Equal("application/vnd.skycd.custom", registry.ResolveExtension(".two"));

        model.SelectedMimeType = model.FilteredMimeTypes.Single(row => row.MimeType == "image/jpeg");
        model.RemoveMimeMappingCommand.Execute(null);
        Assert.DoesNotContain(model.FilteredMimeTypes, row => row.MimeType == "image/jpeg");
        model.ResetMimeMappingsCommand.Execute(null);
        Assert.Empty(model.GetMimeTypeOverrides());
        Assert.Contains(model.FilteredMimeTypes, row => row.MimeType == "image/jpeg");
    }

    [Fact]
    public async Task UpdateAsksThenSchedulesOneCatalogRefresh()
    {
        var registry = new MimeTypeRegistry();
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(registry);
        var confirms = 0;
        var notices = 0;
        var scheduled = 0;
        model.SetMimeCatalogUpdate(
            (_, _) =>
            {
                confirms++;
                return Task.FromResult(true);
            },
            (_, _) =>
            {
                notices++;
                return Task.CompletedTask;
            },
            () =>
            {
                scheduled++;
                return Task.CompletedTask;
            });

        await model.UpdateMimeCatalogCommand.ExecuteAsync(null);
        Assert.Equal(1, confirms);
        Assert.Equal(1, notices);
        Assert.Equal(1, scheduled);

        model.SetMimeCatalogUpdate((_, _) => Task.FromResult(false), (_, _) => Task.CompletedTask, () =>
        {
            scheduled++;
            return Task.CompletedTask;
        });
        await model.UpdateMimeCatalogCommand.ExecuteAsync(null);
        Assert.Equal(1, scheduled);
    }

    [Fact]
    public void MissingKeepsTypesAlreadyInTheBundledTable()
    {
        var registry = new MimeTypeRegistry();
        using var stream = new MemoryStream("""
            {
              "image/jpeg": { "extensions": ["jpeg", "jpg"] },
              "application/vnd.skycd.new": { "extensions": ["newfmt"] }
            }
            """u8.ToArray());
        var types = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        MimeTypeRegistry.ReadCatalog(stream, types);
        var missing = registry.Missing(types.ToDictionary(
            row => row.Key,
            row => (IReadOnlyCollection<string>)row.Value,
            StringComparer.Ordinal));
        Assert.DoesNotContain(missing, row => row.MimeType == "image/jpeg");
        var added = Assert.Single(missing);
        Assert.Equal("application/vnd.skycd.new", added.MimeType);
        Assert.Equal([".newfmt"], added.Extensions);
    }

    private sealed class TestFileReader(bool withExtension = true) : IFileReaderCapability
    {
        public FileFormatDescriptor SupportedFormat => new("test", "Test",
            withExtension ? ["SCDMETA", ".scdmeta", "*"] : [],
            withExtension ? ["APPLICATION/VND.SKYCD.TEST", "video/*"] : ["application/vnd.skycd.extensionless"], true, false);

        public Task ReadAsync(string sourcePath, SkyCD.SDK.Database.Catalog.ICatalog catalog,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
