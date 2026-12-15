using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.UndoRedo;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class TagDefinitionUndoTests : IDisposable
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
            Tags = (TagDocumentRepository)repositories.For<TagDocument>();
            Service = new CatalogTagService(Catalog, Tags);
            Undo = new CatalogUndoManager(Catalog);
        }

        public Container Container { get; }
        public CatalogDocumentRepository Catalog { get; }
        public TagDocumentRepository Tags { get; }
        public CatalogTagService Service { get; }
        public CatalogUndoManager Undo { get; }

        public void Dispose() => Container.Dispose();
    }

    private static void SeedEntry(CatalogDocumentRepository catalog, string id)
    {
        catalog.Save(id, new CatalogDocument
        {
            Id = id,
            Name = id,
            Type = SkyCD.Documents.Enum.CatalogDocumentType.File,
            Properties = new PropertiesCollection()
        });
    }

    private static IReadOnlyList<string> Assigned(CatalogTagService service, string entryId) =>
        service.GetEntryTagIds(entryId);

    private static void AddProperty(CatalogDocumentRepository catalog, string id, string key, object? value)
    {
        var entry = catalog.Get(id)!;
        catalog.Save(id, new CatalogDocument
        {
            Id = entry.Id,
            Name = entry.Name,
            ParentId = entry.ParentId,
            Type = entry.Type,
            Size = entry.Size,
            ChildrenCount = entry.ChildrenCount,
            ContentsState = entry.ContentsState,
            Status = entry.Status,
            Properties = new PropertiesCollection(entry.Properties) { [key] = value }
        });
    }

    [Fact]
    public async System.Threading.Tasks.Task CreateTag_UndoRemovesAndRedoRestores()
    {
        using var stack = new Stack();
        var tag = stack.Service.CreateTag("Blue");
        stack.Undo.RecordTagCreated(stack.Tags, stack.Catalog, tag.Id, tag.Name);

        Assert.NotNull(stack.Tags.Get(tag.Id));

        await stack.Undo.UndoAsync();
        Assert.Null(stack.Tags.Get(tag.Id));

        await stack.Undo.RedoAsync();
        Assert.Equal("Blue", stack.Tags.Get(tag.Id)?.Name);
    }

    [Fact]
    public async System.Threading.Tasks.Task RenameTag_UndoRestoresOldName()
    {
        using var stack = new Stack();
        var tag = stack.Service.CreateTag("Blue");
        stack.Service.RenameTag(tag.Id, "Azure");
        stack.Undo.RecordTagRenamed(stack.Tags, tag.Id, "Blue", "Azure");

        Assert.Equal("Azure", stack.Tags.Get(tag.Id)?.Name);

        await stack.Undo.UndoAsync();
        Assert.Equal("Blue", stack.Tags.Get(tag.Id)?.Name);

        await stack.Undo.RedoAsync();
        Assert.Equal("Azure", stack.Tags.Get(tag.Id)?.Name);
    }

    [Fact]
    public async System.Threading.Tasks.Task DeleteTag_UndoRestoresTagAndAssignments()
    {
        using var stack = new Stack();
        SeedEntry(stack.Catalog, "e1");
        SeedEntry(stack.Catalog, "e2");
        var tag = stack.Service.CreateTag("Blue");
        stack.Service.AssignTags(["e1", "e2"], [tag.Id]);
        var affected = new Dictionary<string, IReadOnlyList<string>>
        {
            ["e1"] = Assigned(stack.Service, "e1"),
            ["e2"] = Assigned(stack.Service, "e2")
        };

        stack.Service.DeleteTag(tag.Id);
        stack.Undo.RecordTagDeleted(stack.Catalog, stack.Tags, tag.Id, tag.Name, affected);

        Assert.Null(stack.Tags.Get(tag.Id));
        Assert.Empty(Assigned(stack.Service, "e1"));

        await stack.Undo.UndoAsync();
        Assert.Equal("Blue", stack.Tags.Get(tag.Id)?.Name);
        Assert.Equal([tag.Id], Assigned(stack.Service, "e1"));
        Assert.Equal([tag.Id], Assigned(stack.Service, "e2"));

        await stack.Undo.RedoAsync();
        Assert.Null(stack.Tags.Get(tag.Id));
        Assert.Empty(Assigned(stack.Service, "e1"));
    }

    [Fact]
    public async System.Threading.Tasks.Task MergeTags_UndoRestoresSourceAndAssignments()
    {
        using var stack = new Stack();
        SeedEntry(stack.Catalog, "e1");
        SeedEntry(stack.Catalog, "e2");
        var source = stack.Service.CreateTag("Old");
        var target = stack.Service.CreateTag("New");
        stack.Service.AssignTags(["e1"], [source.Id]);
        stack.Service.AssignTags(["e2"], [target.Id]);
        var affected = new Dictionary<string, IReadOnlyList<string>>
        {
            ["e1"] = Assigned(stack.Service, "e1"),
            ["e2"] = Assigned(stack.Service, "e2")
        };

        stack.Service.MergeTags(source.Id, target.Id);
        stack.Undo.RecordTagsMerged(stack.Catalog, stack.Tags, source.Id, source.Name, target.Id, affected);

        Assert.Null(stack.Tags.Get(source.Id));
        Assert.Equal([target.Id], Assigned(stack.Service, "e1"));

        await stack.Undo.UndoAsync();
        Assert.Equal("Old", stack.Tags.Get(source.Id)?.Name);
        Assert.Equal([source.Id], Assigned(stack.Service, "e1"));
        Assert.Equal([target.Id], Assigned(stack.Service, "e2"));

        await stack.Undo.RedoAsync();
        Assert.Null(stack.Tags.Get(source.Id));
        Assert.Equal([target.Id], Assigned(stack.Service, "e1"));
        Assert.Equal([target.Id], Assigned(stack.Service, "e2"));
    }

    [Fact]
    public async System.Threading.Tasks.Task CreateTag_UndoStripsLegacyJsonAssignmentsAndKeepsOtherProperties()
    {
        using var stack = new Stack();
        var tag = stack.Service.CreateTag("Blue");
        SeedEntry(stack.Catalog, "e1");
        AddProperty(stack.Catalog, "e1", "Tags", $"[{System.Text.Json.JsonSerializer.Serialize(tag.Id)}]");
        AddProperty(stack.Catalog, "e1", "Comment", "keep");

        stack.Undo.RecordTagCreated(stack.Tags, stack.Catalog, tag.Id, tag.Name);

        await stack.Undo.UndoAsync();
        Assert.Empty(Assigned(stack.Service, "e1"));
        Assert.Equal("keep", stack.Catalog.Get("e1")!.Properties["Comment"]);

        await stack.Undo.RedoAsync();
        Assert.Equal("Blue", stack.Tags.Get(tag.Id)?.Name);
    }

    [Fact]
    public async System.Threading.Tasks.Task DeleteTag_UndoRestoresExactAssignmentsAndKeepsOtherProperties()
    {
        using var stack = new Stack();
        SeedEntry(stack.Catalog, "e1");
        var kept = stack.Service.CreateTag("Kept");
        var doomed = stack.Service.CreateTag("Doomed");
        stack.Service.AssignTags(["e1"], [kept.Id, doomed.Id]);
        AddProperty(stack.Catalog, "e1", "Comment", "keep");
        var affected = new Dictionary<string, IReadOnlyList<string>>
        {
            ["e1"] = Assigned(stack.Service, "e1")
        };

        stack.Service.DeleteTag(doomed.Id);
        stack.Undo.RecordTagDeleted(stack.Catalog, stack.Tags, doomed.Id, doomed.Name, affected);

        await stack.Undo.UndoAsync();
        Assert.Equal(affected["e1"], Assigned(stack.Service, "e1"));
        Assert.Equal("keep", stack.Catalog.Get("e1")!.Properties["Comment"]);

        await stack.Undo.RedoAsync();
        Assert.Equal([kept.Id], Assigned(stack.Service, "e1"));
        Assert.Equal("keep", stack.Catalog.Get("e1")!.Properties["Comment"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task MergeTags_UndoRestoresExactAssignmentsAndKeepsOtherProperties()
    {
        using var stack = new Stack();
        SeedEntry(stack.Catalog, "e1");
        var source = stack.Service.CreateTag("Source");
        var target = stack.Service.CreateTag("Target");
        var other = stack.Service.CreateTag("Other");
        stack.Service.AssignTags(["e1"], [source.Id, target.Id, other.Id]);
        AddProperty(stack.Catalog, "e1", "Comment", "keep");
        var affected = new Dictionary<string, IReadOnlyList<string>>
        {
            ["e1"] = Assigned(stack.Service, "e1")
        };

        stack.Service.MergeTags(source.Id, target.Id);
        stack.Undo.RecordTagsMerged(stack.Catalog, stack.Tags, source.Id, source.Name, target.Id, affected);

        await stack.Undo.UndoAsync();
        Assert.Equal(affected["e1"], Assigned(stack.Service, "e1"));
        Assert.Equal("keep", stack.Catalog.Get("e1")!.Properties["Comment"]);

        await stack.Undo.RedoAsync();
        Assert.Equal([other.Id, target.Id], Assigned(stack.Service, "e1"));
        Assert.Equal("keep", stack.Catalog.Get("e1")!.Properties["Comment"]);
    }
}

