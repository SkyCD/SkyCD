using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using SkyCD.SDK.Capabilities.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Locations;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Staging;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LocationAssignmentTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    private sealed class Stack : IDisposable
    {
        public Stack()
        {
            Container = new Container();
            new CouchbaseServiceRegistrator().RegisterServices(Container);
            var repositories = Container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
            Locations = (LocationDocumentRepository)repositories.For<LocationDocument>();
            Service = new CatalogLocationService(Catalog, Locations);
        }

        public Container Container { get; }

        public CatalogDocumentRepository Catalog { get; }

        public LocationDocumentRepository Locations { get; }

        public CatalogLocationService Service { get; }

        public void Dispose() => Container.Dispose();
    }

    private static Stack CreateStack() => new();

    private static CatalogDocument Entry(string id, string? parentId = null, CatalogDocumentType type = CatalogDocumentType.File)
    {
        return new CatalogDocument
        {
            Id = id,
            Name = id,
            ParentId = parentId,
            Type = type,
            Size = 100,
            ChildrenCount = 0,
            Properties = new PropertiesCollection()
        };
    }

    [Fact]
    public void Create_RenameAndDuplicateNames_AreValidated()
    {
        using var stack = CreateStack();
        var garage = stack.Service.CreateLocation("Garage");
        Assert.Equal("loc-garage", garage.Id);

        Assert.Throws<LocationDuplicateNameException>(() => stack.Service.CreateLocation("garage"));
        Assert.Throws<LocationDuplicateNameException>(() => stack.Service.CreateLocation("  GARAGE  "));
        Assert.Throws<LocationNameRequiredException>(() => stack.Service.CreateLocation("   "));

        stack.Service.RenameLocation(garage.Id, "Shelf A");
        Assert.Equal("Shelf A", stack.Service.GetLocations().Single().Name);
        Assert.Throws<LocationDuplicateNameException>(() =>
        {
            var other = stack.Service.CreateLocation("Other");
            stack.Service.RenameLocation(other.Id, "shelf a");
        });
    }

    [Fact]
    public void PresetCopiesIntoTheCatalogWithoutReplacingItsOwnLocation()
    {
        using var stack = CreateStack();
        var preset = new LocationDocument
        {
            Id = "installation-preset",
            Name = "Archive",
            IsGeographic = true,
            Address = "Warehouse 1",
            Latitude = 54.6872,
            Longitude = 25.2797
        };

        var stored = stack.Locations.GetOrCreateFromPreset(preset);
        var selected = stack.Locations.GetOrCreateFromPreset(new LocationDocument
        {
            Name = "archive",
            Address = "Different address"
        });
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("file", Entry("file", "media"));
        stack.Service.SetEntryLocation("media", selected.Id);

        Assert.NotEqual(preset.Id, stored.Id);
        Assert.Equal(stored.Id, selected.Id);
        Assert.Equal(preset.Address, selected.Address);
        Assert.Equal(preset.Latitude, selected.Latitude);
        Assert.Equal(preset.Longitude, selected.Longitude);
        Assert.Single(stack.Locations.GetAll());
        Assert.Equal("Archive", stack.Service.GetEffectiveLocationName(stack.Catalog.Get("file")!));
    }

    [Fact]
    public void Assignments_SurviveRepositoryRecreation()
    {
        using (var stack = CreateStack())
        {
            stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
            stack.Catalog.Save("file", Entry("file", "media"));
            var garage = stack.Service.CreateLocation("Garage");
            stack.Service.SetEntryLocation("media", garage.Id);
            stack.Service.SetEntryLocation("file", garage.Id);
        }

        using var reopened = CreateStack();
        var service = reopened.Service;
        var location = service.GetLocations().Single();
        Assert.Equal("Garage", location.Name);
        Assert.Equal(location.Id, service.GetEntryOwnLocationId("media"));
        var persisted = reopened.Catalog.Get("media")!.Properties;
        Assert.Equal(location.Id, Assert.IsType<ItemLocation>(persisted[KnownPropertyKeys.ItemLocation]).SourceId);
        Assert.DoesNotContain("LocationId", persisted.Keys);
        Assert.Equal(location.Id, service.GetEntryEffectiveLocationId("file"));
    }

    [Fact]
    public void Inheritance_MediaRootLocationReachesDescendants()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("folder", Entry("folder", "media", CatalogDocumentType.Folder));
        stack.Catalog.Save("file", Entry("file", "folder"));
        var garage = stack.Service.CreateLocation("Garage");
        stack.Service.SetEntryLocation("media", garage.Id);

        Assert.Equal(garage.Id, stack.Service.GetEntryEffectiveLocationId("file"));
        Assert.Null(stack.Service.GetEntryOwnLocationId("file"));
        var projected = stack.Service.ProjectLocations(stack.Catalog.GetAll()).Single(entry => entry.Id == "file");
        Assert.Equal(garage.Id, projected.ProjectedLocation?.SourceId);
        Assert.Equal("Garage", projected.ProjectedLocation?.Name);
        Assert.Equal("Garage", stack.Service.GetEffectiveLocationName(stack.Catalog.Get("file")!));
    }

    [Fact]
    public void Inheritance_EntryOverrideWinsOverInheritedAndClearingFallsBack()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("file", Entry("file", "media"));
        var garage = stack.Service.CreateLocation("Garage");
        var shelf = stack.Service.CreateLocation("Shelf");
        stack.Service.SetEntryLocation("media", garage.Id);

        stack.Service.SetEntryLocation("file", shelf.Id);
        Assert.Equal(shelf.Id, stack.Service.GetEntryEffectiveLocationId("file"));

        stack.Service.SetEntryLocation("file", null);
        Assert.Null(stack.Service.GetEntryOwnLocationId("file"));
        Assert.Equal(garage.Id, stack.Service.GetEntryEffectiveLocationId("file"));
    }

    [Fact]
    public void CountUsages_CountsInheritedUsage()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("folder", Entry("folder", "media", CatalogDocumentType.Folder));
        stack.Catalog.Save("file", Entry("file", "folder"));
        stack.Catalog.Save("other", Entry("other"));
        var garage = stack.Service.CreateLocation("Garage");
        var shelf = stack.Service.CreateLocation("Shelf");
        stack.Service.SetEntryLocation("media", garage.Id);
        stack.Service.SetEntryLocation("other", shelf.Id);

        Assert.Equal(3, stack.Service.CountUsages(garage.Id));
        Assert.Equal(1, stack.Service.CountDirectUsages(garage.Id));
        Assert.Equal(1, stack.Service.CountUsages(shelf.Id));
        Assert.Equal(3, stack.Service.GetEntriesWithLocation(garage.Id).Count);
    }

    [Fact]
    public void Merge_MovesAssignmentsDeletesSourceAndLeavesNoOrphans()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("file", Entry("file", "media"));
        stack.Catalog.Save("b", Entry("b"));
        var source = stack.Service.CreateLocation("Old");
        var target = stack.Service.CreateLocation("New");
        stack.Service.SetEntryLocation("media", source.Id);
        stack.Service.SetEntryLocation("b", source.Id);

        stack.Service.MergeLocations(source.Id, target.Id);

        Assert.Equal(target.Id, stack.Service.GetEntryOwnLocationId("media"));
        Assert.Equal(target.Id, stack.Service.GetEntryEffectiveLocationId("file"));
        Assert.Equal(target.Id, stack.Service.GetEntryOwnLocationId("b"));
        Assert.DoesNotContain(stack.Service.GetLocations(), location => location.Id == source.Id);
        Assert.Throws<LocationNotFoundException>(() => stack.Service.MergeLocations(source.Id, target.Id));
    }

    [Fact]
    public void Delete_SweepsAssignmentsAndDescendantsFallBack()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("file", Entry("file", "media"));
        stack.Catalog.Save("b", Entry("b"));
        var doomed = stack.Service.CreateLocation("Temp");
        var kept = stack.Service.CreateLocation("Kept");
        stack.Service.SetEntryLocation("media", doomed.Id);
        stack.Service.SetEntryLocation("b", doomed.Id);
        stack.Service.SetEntryLocation("file", kept.Id);

        stack.Service.DeleteLocation(doomed.Id);

        Assert.Null(stack.Service.GetEntryOwnLocationId("media"));
        Assert.Null(stack.Service.GetEntryOwnLocationId("b"));
        Assert.Equal(kept.Id, stack.Service.GetEntryEffectiveLocationId("file"));
        Assert.DoesNotContain(stack.Service.GetLocations(), location => location.Id == doomed.Id);
        Assert.Throws<LocationNotFoundException>(() => stack.Service.DeleteLocation(doomed.Id));
    }

    [Fact]
    public void Delete_RemovesAnInheritedLocationWithoutTouchingOtherOverrides()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("media", Entry("media", type: CatalogDocumentType.Media));
        stack.Catalog.Save("file", Entry("file", "media"));
        var garage = stack.Service.CreateLocation("Garage");
        var shelf = stack.Service.CreateLocation("Shelf");
        stack.Service.SetEntryLocation("media", garage.Id);
        stack.Service.SetEntryLocation("file", shelf.Id);

        stack.Service.DeleteLocation(garage.Id);

        Assert.Null(stack.Service.GetEntryEffectiveLocationId("media"));
        Assert.Equal(shelf.Id, stack.Service.GetEntryEffectiveLocationId("file"));
    }

    [Fact]
    public void RemoveMissingLocationReferences_CleansDanglingAssignments()
    {
        using var stack = CreateStack();
        stack.Catalog.Save("a", Entry("a"));
        var kept = stack.Service.CreateLocation("Kept");
        stack.Service.SetEntryLocation("a", kept.Id);

        var entry = stack.Catalog.Get("a")!;
        var tampered = new PropertiesCollection(entry.Properties)
        {
            [KnownPropertyKeys.ItemLocation] = new ItemLocation { SourceId = "loc-ghost" }
        };
        stack.Catalog.Save("a", new CatalogDocument
        {
            Id = entry.Id,
            Name = entry.Name,
            ParentId = entry.ParentId,
            Type = entry.Type,
            Size = entry.Size,
            ChildrenCount = entry.ChildrenCount,
            ContentsState = entry.ContentsState,
            Status = entry.Status,
            Properties = tampered
        });

        Assert.Equal(1, stack.Service.RemoveMissingLocationReferences());
        Assert.Null(stack.Service.GetEntryOwnLocationId("a"));
        Assert.Equal(0, stack.Service.RemoveMissingLocationReferences());
        Assert.Equal("Kept", stack.Service.GetLocations().Single().Name);
    }

    [Fact]
    public void ImportedItemLocationBindsByNameWhenTheSourceIdIsOutsideTheCatalog()
    {
        using var stack = CreateStack();
        var existing = stack.Service.CreateLocation("Other shelf");
        var entry = new CatalogDocument
        {
            Id = "a",
            Name = "a",
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.ItemLocation] = new ItemLocation
                {
                    SourceId = existing.Id,
                    Name = "Shelf B",
                    Floor = "2",
                    City = "Vilnius"
                }
            }
        };

        stack.Service.BindImportedLocation(entry, sourceLocationIds: null);
        stack.Catalog.Save(entry.Id, entry);

        var location = Assert.Single(stack.Service.GetLocations(), item => item.Name == "Shelf B");
        Assert.Equal(location.Id, stack.Service.GetEntryOwnLocationId("a"));
        Assert.Equal("2", location.Floor);
        Assert.Equal("Vilnius", location.City);
        Assert.Equal(location.Id, Assert.IsType<ItemLocation>(entry.Properties[KnownPropertyKeys.ItemLocation]).SourceId);
        Assert.DoesNotContain("LocationId", entry.Properties.Keys);
    }

    [Fact]
    public void LocationId_IsAUserAnnotationAndSurvivesRescanMerge()
    {
        Assert.True(MediaAnnotationPolicy.IsUserAnnotation("LocationId"));
        Assert.True(MediaAnnotationPolicy.IsUserAnnotation(KnownPropertyKeys.ItemLocation));

        var staged = new[]
        {
            new CatalogDocument
            {
                Id = "media",
                Name = "media",
                Type = CatalogDocumentType.Media,
                Properties = new PropertiesCollection(new Dictionary<string, object?>
                {
                    ["Title"] = "media"
                })
            }
        };
        var existing = new[]
        {
            new CatalogDocument
            {
                Id = "media",
                Name = "media",
                Type = CatalogDocumentType.Media,
                Properties = new PropertiesCollection(new Dictionary<string, object?>
                {
                    ["Title"] = "media",
                    ["LocationId"] = "loc-garage"
                })
            }
        };

        var merged = new CatalogEntryMerger().Merge(staged, existing);

        Assert.Equal("loc-garage", merged.Single().Properties["LocationId"]?.ToString());
    }
}
