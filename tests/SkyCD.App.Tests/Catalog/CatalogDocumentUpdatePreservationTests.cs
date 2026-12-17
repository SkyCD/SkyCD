using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.UndoRedo.Actions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests.Catalog;

public sealed class CatalogDocumentUpdatePreservationTests : IDisposable
{
    private const string EntryId = "entry";
    private const string ParentId = "folder";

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
            Tags = (TagDocumentRepository)repositories.For<TagDocument>();
            TagService = new CatalogTagService(Catalog, Tags);
            Seed();
        }

        public Container Container { get; }

        public CatalogDocumentRepository Catalog { get; }

        public TagDocumentRepository Tags { get; }

        public CatalogTagService TagService { get; }

        private void Seed()
        {
            Catalog.Save(EntryId, CreateDocument());
        }

        public void Dispose() => Container.Dispose();
    }

    private static CatalogDocument CreateDocument() => new()
    {
        Id = EntryId,
        Name = "Original",
        ParentId = ParentId,
        Type = CatalogDocumentType.File,
        Size = 4096,
        ChildrenCount = 3,
        ContentsState = CatalogContentsState.Incomplete,
        Status = "Watched",
        UnresolvedAscdStatus = "ASCD-Legacy",
        Properties = new PropertiesCollection(new Dictionary<string, object?>
        {
            ["Comment"] = "old-comment",
            ["Custom"] = "keep-me",
            ["Tags"] = new List<string> { "existing-tag" }
        })
    };

    private static void AssertUnchangedFields(CatalogDocument document)
    {
        Assert.Equal(EntryId, document.Id);
        Assert.Equal(ParentId, document.ParentId);
        Assert.Equal(CatalogDocumentType.File, document.Type);
        Assert.Equal(4096, document.Size);
        Assert.Equal(3, document.ChildrenCount);
        Assert.Equal(CatalogContentsState.Incomplete, document.ContentsState);
        Assert.Equal("keep-me", document.Properties["Custom"]);
    }

    [Fact]
    public void DocumentCopyHelpers_PreservePersistentAndProjectedFields()
    {
        var source = CreateDocument();
        source.SetDisplayName("Preferred title");
        source.SetDecoration("Overdue", "badge-icon", "Return the item", true);
        var location = new ItemLocation { SourceId = "loc-1", Name = "Shelf" };
        source.SetProjectedLocation(location);

        var renamed = source.WithName("Renamed");
        Assert.Equal("Renamed", renamed.Name);
        AssertProjections(source, renamed);

        var properties = new PropertiesCollection(source.Properties) { ["Custom"] = "changed" };
        var withProperties = source.WithProperties(properties);
        Assert.Equal("changed", withProperties.Properties["Custom"]);
        Assert.Equal("Original", withProperties.Name);
        Assert.Equal("Watched", withProperties.Status);
        Assert.Equal("ASCD-Legacy", withProperties.UnresolvedAscdStatus);
        AssertProjections(source, withProperties);

        var withStatus = source.WithStatus(null, null);
        Assert.Equal("Original", withStatus.Name);
        Assert.Null(withStatus.Status);
        Assert.Null(withStatus.UnresolvedAscdStatus);
        Assert.Equal("keep-me", withStatus.Properties["Custom"]);
        AssertProjections(source, withStatus);

        var reknown = source.WithSize(100, true, 1);
        Assert.Equal(100, reknown.Size);
        Assert.Equal(1, reknown.ChildrenCount);
        Assert.Equal(EntryId, reknown.Id);
        Assert.Equal(ParentId, reknown.ParentId);
        Assert.Equal(CatalogDocumentType.File, reknown.Type);
        Assert.Equal(CatalogContentsState.Incomplete, reknown.ContentsState);
        Assert.Equal("Watched", reknown.Status);
        Assert.Equal("ASCD-Legacy", reknown.UnresolvedAscdStatus);
        Assert.Equal("keep-me", reknown.Properties["Custom"]);
        Assert.False(reknown.Properties.ContainsKey(CatalogDocument.SizeKnownPropertyKey));
        AssertProjections(source, reknown);

        var unknown = source.WithSize(4096, false);
        Assert.Equal(4096, unknown.Size);
        Assert.Equal(false, unknown.Properties[CatalogDocument.SizeKnownPropertyKey]);
        Assert.Equal("Watched", unknown.Status);
        Assert.Equal("ASCD-Legacy", unknown.UnresolvedAscdStatus);
        AssertProjections(source, unknown);
    }

    private static void AssertProjections(CatalogDocument expected, CatalogDocument actual)
    {
        Assert.Same(expected.ProjectedLocation, actual.ProjectedLocation);
        Assert.Equal(expected.DisplayName, actual.DisplayName);
        Assert.Equal(expected.BadgeText, actual.BadgeText);
        Assert.Equal(expected.BadgeIcon, actual.BadgeIcon);
        Assert.Equal(expected.BadgeTooltip, actual.BadgeTooltip);
        Assert.Equal(expected.BadgeAttention, actual.BadgeAttention);
    }

    [Fact]
    public async Task RenameAction_PreservesEveryOtherField()
    {
        using var stack = new Stack();
        var action = new RenameCatalogAction(stack.Catalog, EntryId, "Original", "Renamed");

        await action.UndoAsync();

        var undone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(undone);
        Assert.Equal("Original", undone.Name);
        Assert.Equal("Watched", undone.Status);
        Assert.Equal("ASCD-Legacy", undone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", undone.Properties["Comment"]);

        await action.RedoAsync();

        var redone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(redone);
        Assert.Equal("Renamed", redone.Name);
        Assert.Equal("Watched", redone.Status);
        Assert.Equal("ASCD-Legacy", redone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", redone.Properties["Comment"]);
    }

    [Fact]
    public async Task ChangeStatusAction_PreservesEveryOtherField()
    {
        using var stack = new Stack();
        stack.Catalog.Save(EntryId, stack.Catalog.Get(EntryId)!.WithStatus("Plan to Watch", null));
        var action = new ChangeStatusAction(
            stack.Catalog,
            EntryId,
            oldStatus: "Watched",
            newStatus: "Plan to Watch",
            oldUnresolvedAscdStatus: "ASCD-Legacy");

        await action.UndoAsync();

        var undone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(undone);
        Assert.Equal("Original", undone.Name);
        Assert.Equal("Watched", undone.Status);
        Assert.Equal("ASCD-Legacy", undone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", undone.Properties["Comment"]);

        await action.RedoAsync();

        var redone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(redone);
        Assert.Equal("Original", redone.Name);
        Assert.Equal("Plan to Watch", redone.Status);
        Assert.Null(redone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", redone.Properties["Comment"]);
    }

    [Fact]
    public async Task ChangeCommentAction_PreservesEveryOtherField()
    {
        using var stack = new Stack();
        var action = new ChangeCommentAction(stack.Catalog, EntryId, "old-comment", "new-comment");

        await action.UndoAsync();

        var undone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(undone);
        Assert.Equal("Original", undone.Name);
        Assert.Equal("Watched", undone.Status);
        Assert.Equal("ASCD-Legacy", undone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", undone.Properties["Comment"]);

        await action.RedoAsync();

        var redone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(redone);
        Assert.Equal("Original", redone.Name);
        Assert.Equal("Watched", redone.Status);
        Assert.Equal("ASCD-Legacy", redone.UnresolvedAscdStatus);
        Assert.Equal("new-comment", redone.Properties["Comment"]);
    }

    [Fact]
    public async Task ChangePropertyAction_PreservesEveryOtherField()
    {
        using var stack = new Stack();
        var action = new ChangePropertyAction(stack.Catalog, EntryId, "Custom", "old-value", "new-value");

        await action.UndoAsync();

        var undone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFieldsExceptCustom(undone);
        Assert.Equal("old-value", undone.Properties["Custom"]);
        Assert.Equal("Original", undone.Name);
        Assert.Equal("Watched", undone.Status);
        Assert.Equal("ASCD-Legacy", undone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", undone.Properties["Comment"]);

        await action.RedoAsync();

        var redone = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFieldsExceptCustom(redone);
        Assert.Equal("new-value", redone.Properties["Custom"]);
        Assert.Equal("Original", redone.Name);
        Assert.Equal("Watched", redone.Status);
        Assert.Equal("ASCD-Legacy", redone.UnresolvedAscdStatus);
        Assert.Equal("old-comment", redone.Properties["Comment"]);
    }

    private static void AssertUnchangedFieldsExceptCustom(CatalogDocument document)
    {
        Assert.Equal(EntryId, document.Id);
        Assert.Equal(ParentId, document.ParentId);
        Assert.Equal(CatalogDocumentType.File, document.Type);
        Assert.Equal(4096, document.Size);
        Assert.Equal(3, document.ChildrenCount);
        Assert.Equal(CatalogContentsState.Incomplete, document.ContentsState);
    }

    [Fact]
    public void CatalogTagStorage_PreservesEveryOtherField()
    {
        using var stack = new Stack();
        var tag = stack.TagService.CreateTag("Favorites");

        stack.TagService.SetEntryTags(EntryId, [tag.Id]);

        var updated = stack.Catalog.Get(EntryId)!;
        AssertUnchangedFields(updated);
        Assert.Equal("Original", updated.Name);
        Assert.Equal("Watched", updated.Status);
        Assert.Equal("ASCD-Legacy", updated.UnresolvedAscdStatus);
        Assert.Equal("old-comment", updated.Properties["Comment"]);
        var storedTags = Assert.IsAssignableFrom<IEnumerable<object?>>(
            updated.Properties[CatalogTagStorage.TagsPropertyKey]);
        Assert.Equal([tag.Id], storedTags.Select(value => value?.ToString()));
    }
}
