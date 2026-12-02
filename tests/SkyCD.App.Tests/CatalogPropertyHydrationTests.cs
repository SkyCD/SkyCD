using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.UndoRedo;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogPropertyHydrationTests
{
    [Theory]
    [InlineData("tr-TR", "en-US", "I", "i")]
    [InlineData("en-US", "tr-TR", "I", "ı")]
    public void RepositoryReadsAndEditsRetainBothExactKeysAcrossCultures(
        string sourceCulture, string loadedCulture, string firstKey, string secondKey)
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(sourceCulture);
            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("catalog"));
            var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
            var document = new CatalogDocument
            {
                Id = "entry",
                Name = "Entry",
                Properties = new PropertiesCollection
                {
                    [firstKey] = "first",
                    [secondKey] = "second",
                    ["Comment"] = "untouched",
                    ["Nested"] = new List<object?> { new Dictionary<string, object?> { ["I"] = "one", ["i"] = "two" } }
                }
            };
            Assert.Equal(4, document.Properties.Count);
            repository.Save(document.Id, document);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(loadedCulture);
            repository.InvalidateSnapshot();
            Assert.Equal(0, StringComparer.CurrentCultureIgnoreCase.Compare(firstKey, secondKey));

            var direct = Assert.IsType<CatalogDocument>(repository.Get(document.Id));
            var queried = Assert.Single(repository.GetAll());
            foreach (var loaded in new[] { direct, queried })
            {
                Assert.Equal(4, loaded.Properties.Count);
                Assert.Equal("first", loaded.Properties[firstKey]);
                Assert.Equal("second", loaded.Properties[secondKey]);
                Assert.Equal("untouched", loaded.Properties["cOmMeNt"]);
                var nested = Assert.IsType<Dictionary<string, object?>>(
                    Assert.Single(Assert.IsType<List<object?>>(loaded.Properties["Nested"])));
                Assert.Equal("one", nested["I"]);
                Assert.Equal("two", nested["i"]);
            }

            var edited = queried.WithName("Renamed");
            edited.Properties[secondKey] = "edited second";
            edited.Properties["COMMENT"] = "edited comment";
            Assert.Equal(4, edited.Properties.Count);
            Assert.Equal("second", queried.Properties[secondKey]);
            Assert.Equal("untouched", queried.Properties["Comment"]);
            Assert.Contains("Comment", edited.Properties.Keys);

            repository.Save(edited.Id, edited);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(sourceCulture);
            repository.InvalidateSnapshot();
            var reopened = Assert.Single(repository.GetAll());
            Assert.Equal("Renamed", reopened.Name);
            Assert.Equal("first", reopened.Properties[firstKey]);
            Assert.Equal("edited second", reopened.Properties[secondKey]);
            Assert.Equal("edited comment", reopened.Properties["comment"]);
            Assert.Equal(4, reopened.Properties.Count);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("second")]
    [InlineData(null)]
    public async Task PropertyUndoRestoresTheExactRemovedKeyWithoutReplacingItsAlias(string? secondValue)
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("catalog"));
            var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
            var original = new CatalogDocument
            {
                Id = "entry",
                Name = "Entry",
                Properties = new PropertiesCollection { ["I"] = "first", ["i"] = secondValue }
            };
            repository.Save(original.Id, original);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var document = Assert.IsType<CatalogDocument>(repository.Get(original.Id));
            var previousProperties = new PropertiesCollection(document.Properties);
            Assert.True(document.Properties.Remove("i"));
            repository.Save(document.Id, document);
            using var history = new CatalogUndoManager(repository);
            history.RecordPropertyChanges(document, previousProperties);

            Assert.Equal("I", Assert.Single(Assert.Single(repository.GetAll()).Properties).Key);
            await history.UndoAsync();
            var restored = Assert.Single(repository.GetAll()).Properties;
            Assert.Equal(2, restored.Count);
            Assert.Equal("first", restored["I"]);
            Assert.Equal(secondValue, restored["i"]);

            await history.RedoAsync();
            var remaining = Assert.Single(Assert.Single(repository.GetAll()).Properties);
            Assert.Equal("I", remaining.Key);
            Assert.Equal("first", remaining.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void PropertiesDialogShowsExactAliasesAndEditsTheRequestedSpelling()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["I"] = "first",
                ["i"] = "second",
                ["Name"] = "internal name",
                ["NAME"] = "distinct stored value",
                ["Size"] = "old size",
                ["SIZE"] = "user-entered size",
                ["ProbeIdentifier"] = "first shared label",
                ["Probe identifier"] = "second shared label"
            });
            using var dialog = new PropertiesDialogViewModel("entry", "Entry", "icon", string.Empty, properties,
                size: 5, sizeKnown: true);
            Assert.Equal("first", dialog.InfoProperties["I"]);
            Assert.Equal("second", dialog.InfoProperties["i"]);
            Assert.Equal("distinct stored value", dialog.InfoProperties["NAME"]);
            Assert.Equal("user-entered size", dialog.InfoProperties["SIZE"]);
            Assert.DoesNotContain("Name", dialog.InfoProperties.Keys, StringComparer.Ordinal);
            Assert.Equal("first shared label", dialog.InfoProperties["ProbeIdentifier"]);
            Assert.Equal("second shared label", dialog.InfoProperties["Probe identifier"]);

            dialog.ApplyCustomPropertyDefaults([
                new CustomPropertyDocument { Name = "I", DefaultValue = "" },
                new CustomPropertyDocument { Name = "i", DefaultValue = "" }
            ]);
            Assert.Equal(2, dialog.CustomProperties.Count);
            var editable = Assert.Single(dialog.CustomProperties, property => property.Name == "i");
            Assert.Equal("second", editable.DefaultValue);
            editable.DefaultValue = "edited";
            var edited = dialog.GetProperties();
            Assert.Equal("first", edited["I"]);
            Assert.Equal("edited", edited["i"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void SyntheticRowsUseDifferentLabelsFromExistingExactProperties()
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var properties = new PropertiesCollection
            {
                ["Description"] = "description field",
                ["Aprašymas"] = "literal description label",
                ["Size"] = "old size",
                ["Dydis"] = "literal size label"
            };
            using var dialog = new PropertiesDialogViewModel("entry", "Entry", "icon", string.Empty, properties,
                size: 5, sizeKnown: true);

            Assert.Equal("literal description label", dialog.InfoProperties["Aprašymas"]);
            Assert.Equal("description field", dialog.InfoProperties["Description"]);
            Assert.Equal("literal size label", dialog.InfoProperties["Dydis"]);
            Assert.NotEqual("old size", dialog.InfoProperties["Size"]);
            Assert.Equal(4, dialog.InfoProperties.Count);
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Fact]
    public void ConfirmingADefinitionThatMatchesOnlyTheCurrentCultureDoesNotOverwriteTheStoredValue()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var properties = new PropertiesCollection { ["I"] = "stored value" };
            using var dialog = new PropertiesDialogViewModel("entry", "Entry", "icon", string.Empty, properties);
            dialog.ApplyCustomPropertyDefaults([new CustomPropertyDocument { Name = "ı", DefaultValue = "new default" }]);

            var editable = Assert.Single(dialog.CustomProperties);
            Assert.Equal("I", editable.Name);
            Assert.Equal("stored value", editable.DefaultValue);
            dialog.ConfirmCommand.Execute(null);
            var pair = Assert.Single(dialog.GetProperties());
            Assert.Equal("I", pair.Key);
            Assert.Equal("stored value", pair.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MainWindowAcceptsBothNewCultureEquivalentCustomProperties(bool persist)
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("catalog"));
            var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
            var root = new CatalogDocument { Id = "root", Name = "Root", Type = CatalogDocumentType.Folder };
            var file = new CatalogDocument { Id = "file", Name = "File", ParentId = root.Id };
            using var window = CreateViewModel();
            MainWindowViewModel CreateViewModel()
            {
                if (persist)
                {
                    repository.Save(root.Id, root);
                    repository.Save(file.Id, file);
                    return new MainWindowViewModel(new RepositoryManager(database));
                }

                return MainWindowViewModel.CreateForInMemoryCatalog([root, file]);
            }

            var requests = 0;
            window.PropertiesRequested += (_, request) =>
            {
                requests++;
                if (requests == 1)
                {
                    request.Dialog.ApplyCustomPropertyDefaults([
                        new CustomPropertyDocument { Name = "I", DefaultValue = "first default" },
                        new CustomPropertyDocument { Name = "ı", DefaultValue = "second default" }
                    ]);
                    Assert.Equal(2, request.Dialog.CustomProperties.Count);
                    request.Dialog.CustomProperties[0].DefaultValue = "confirmed first";
                    request.Dialog.CustomProperties[1].DefaultValue = "confirmed second";
                    AssertExactValues(request.Dialog.GetProperties());
                    request.Complete(true, request.Dialog.Comments);
                }
                else
                {
                    AssertExactValues(request.Dialog.GetProperties());
                    request.Complete(false, request.Dialog.Comments);
                }
            };
            window.SelectedBrowserItem = window.BrowserItems.Single(item => item.Id == file.Id);
            window.OpenPropertiesCommand.Execute(null);
            if (persist)
            {
                repository.InvalidateSnapshot();
                AssertExactValues(Assert.IsType<CatalogDocument>(repository.Get(file.Id)).Properties);

                Assert.True(window.CanUndo);
                await window.UndoCommand.ExecuteAsync(null);
                Assert.Empty(Assert.IsType<CatalogDocument>(repository.Get(file.Id)).Properties);
                Assert.False(window.CanUndo);

                Assert.True(window.CanRedo);
                await window.RedoCommand.ExecuteAsync(null);
                AssertExactValues(Assert.IsType<CatalogDocument>(repository.Get(file.Id)).Properties);
                Assert.False(window.CanRedo);
            }

            window.SelectedBrowserItem = window.BrowserItems.Single(item => item.Id == file.Id);
            window.OpenPropertiesCommand.Execute(null);
            Assert.Equal(2, requests);

            static void AssertExactValues(PropertiesCollection properties)
            {
                Assert.Equal(2, properties.Count);
                Assert.Equal("confirmed first", properties["I"]);
                Assert.Equal("confirmed second", properties["ı"]);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void ConfirmingRatingAndAnIndependentExactRatingAliasKeepsBothEdits()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var properties = new PropertiesCollection(new Dictionary<string, object?>
            {
                ["Rating"] = 2,
                ["RATING"] = "custom value"
            });
            using var dialog = new PropertiesDialogViewModel("entry", "Entry", "icon", string.Empty, properties);
            dialog.ApplyCustomPropertyDefaults([
                new CustomPropertyDocument { Name = "Rating", DefaultValue = "" },
                new CustomPropertyDocument { Name = "RATING", DefaultValue = "" }
            ]);

            var editable = Assert.Single(dialog.CustomProperties);
            Assert.Equal("RATING", editable.Name);
            Assert.Equal("custom value", editable.DefaultValue);
            editable.DefaultValue = "custom edit";
            dialog.Rating = 3;
            dialog.ConfirmCommand.Execute(null);
            var updated = dialog.GetProperties();
            Assert.Equal("custom edit", updated["RATING"]);
            Assert.Equal(3, dialog.Rating);
            Assert.Equal(3, StarRating.Parse(updated["Rating"]));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("en-US", "I", "i")]
    [InlineData("tr-TR", "I", "ı")]
    public void AmbiguousGroupsRefineCultureOrderWithoutChangingOtherLookups(
        string cultureName, string firstKey, string secondKey)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [firstKey] = 1,
                [secondKey] = 2,
                ["Comment"] = "comment",
                ["À"] = 3,
                ["A\u0300"] = 4
            });

            Assert.Equal("comment", properties["comment"]);
            Assert.Equal(StringComparer.Ordinal.Compare(firstKey, secondKey),
                properties.Comparer.Compare(firstKey, secondKey));
            var samples = new[] { "I", "i", "ı", "İ", "a", "À", "A\u0300", "à", "Comment", "comment", "B" };
            var compare = properties.Comparer.Compare;
            foreach (var first in samples)
                foreach (var second in samples)
                {
                    Assert.Equal(Math.Sign(compare(first, second)), -Math.Sign(compare(second, first)));
                    foreach (var third in samples)
                    {
                        if (compare(first, second) <= 0 && compare(second, third) <= 0)
                        {
                            Assert.True(compare(first, third) <= 0,
                                $"Expected transitive ordering for '{first}', '{second}', '{third}'.");
                        }
                    }
                }

            Assert.Contains(firstKey, properties.Keys);
            Assert.Contains(secondKey, properties.Keys);
            Assert.Equal(properties.Keys.OrderBy(key => key, properties.Comparer), properties.Keys);
            Assert.True(properties.Remove(secondKey));
            Assert.Equal(1, properties[firstKey]);
            var copy = new PropertiesCollection(properties);
            Assert.Equal(1, copy[secondKey]); // A new collection can fold the now-unambiguous name.
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}
