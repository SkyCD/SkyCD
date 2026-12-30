using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.SDK.Database.Catalog.Queries;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.Sources.Live.Configuration;
using SkyCD.Presentation.Scanning;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed class LiveSourceIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task CatalogQueryUpdatesSharedPropertiesAcrossPluginsInItsOriginalCatalog()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var loans = host.ForPlugin("skycd.loans");
        var other = host.ForPlugin("skycd.other");
        foreach (var id in new[] { "one", "two", "three", "other" })
        {
            context.Catalog.Save(id, new CatalogDocument
            {
                Id = id,
                Name = id == "other" ? "unselected" : "disc",
                Type = CatalogDocumentType.Media
            });
        }

        Assert.Equal(1, await other.Active.Items.Where(item => item.Id == "one")
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Properties["loan_state"], "already set")));
        var available = loans.Active.Items
            .Where(item => item.Name == "disc" && (string?)item.Properties["loan_state"] == null);
        Assert.Equal(2, await available.ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Properties["loan_state"], "checked out")
            .SetProperty(item => item.Properties["loan_note"], "municipal library")));
        Assert.Equal(0, await available.ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.Properties["loan_state"], "stale")));
        Assert.Equal("already set", (await loans.Active.Items.FindByIdAsync("one"))!.Properties.GetValueOrDefault("loan_state"));
        Assert.Equal("checked out", (await other.Active.Items.FindByIdAsync("two"))!.Properties.GetValueOrDefault("loan_state"));
        Assert.Null((await loans.Active.Items.FindByIdAsync("other"))!.Properties.GetValueOrDefault("loan_state"));

        var history = System.Text.Json.JsonSerializer.SerializeToElement(new { loanDate = "2026-12-16" });
        var item = other.Active.Items.Where(record => record.Id == "one");
        Assert.Equal(1, await item.ExecuteUpdateAsync(setters =>
            setters.SetProperty(record => record.Properties["loan_history"], history)));
        var stored = (await loans.Active.Items.FindByIdAsync("one"))!.Properties["loan_history"];
        Assert.Equal("2026-12-16", System.Text.Json.JsonSerializer.SerializeToElement(stored)
            .GetProperty("loanDate").GetString());

        var checkedOut = other.Active.Items.Where(item => (string?)item.Properties["loan_state"] == "checked out");
        var records = await checkedOut.ToListAsync();
        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Equal("municipal library", record.Properties["loan_note"]));
        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await checkedOut.ExecuteUpdateAsync(setters => setters.SetProperty(
                item => item.Name, "must not rename the item")));

        using var log = context.Catalog.Collection.Database.GetCollection(ActionLogStore.CollectionName)!;
        using var query = context.Catalog.Collection.Database.CreateQuery(
            $"SELECT plugin_id, operation, model_type FROM {ActionLogStore.CollectionName} WHERE plugin_id IS NOT NULL AND item_id = 'two'");
        using var results = query.Execute();
        var audit = Assert.Single(results.AllResults());
        Assert.Equal("skycd.loans", audit.GetString("plugin_id"));
        Assert.Equal(nameof(ActionLogOperation.Updated), audit.GetString("operation"));
        Assert.Equal(typeof(CatalogItem).AssemblyQualifiedName, audit.GetString("model_type"));

        state.Attach(null);
        Assert.Equal(0, await checkedOut.ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.Properties["loan_state"], null)));
    }

    [Fact]
    public async Task OrdinaryCatalogCollectionMutationsAreAuditedAndPublishChangeEvents()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        using var actor = host.ForPlugin("skycd.editor").Active;
        var history = context.ActionLog;
        using var releaseHistory = (IDisposable)history;
        var inserted = new TaskCompletionSource<IActionLogItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Changed += (_, action) =>
        {
            if (action.ItemId == "audit-direct" && action.Operation == ActionLogOperation.Created) inserted.TrySetResult(action);
        };
        var record = new CatalogItem("audit-direct", "Before", CatalogItemKind.File) { ParentId = "library" };
        await actor.Items.UpsertAsync(record);
        var direct = Assert.Single(await history.Where(action => action.ItemId == record.Id && action.ModelType == typeof(CatalogItem) && action.Operation == ActionLogOperation.Created).ToListAsync());
        Assert.Equal("skycd.editor", direct.PluginId);
        Assert.Equal(typeof(CatalogItem), direct.ModelType);
        Assert.Equal(TimeSpan.Zero, direct.Date.Offset);
        Assert.NotEqual(Guid.Empty, direct.Id);
        var notification = await inserted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("skycd.editor", notification.PluginId);
        var persisted = Assert.IsAssignableFrom<IActionLogItem>(history.FindById(notification.Id));
        Assert.Equal((notification.Id, notification.ModelType, notification.ItemId, notification.Date,
                notification.PluginId, notification.Operation, notification.CollectionName),
            (persisted.Id, persisted.ModelType, persisted.ItemId, persisted.Date,
                persisted.PluginId, persisted.Operation, persisted.CollectionName));
        Assert.Equal(notification.Id, Assert.Single(await history.Where(action => action.Id == notification.Id).ToListAsync()).Id);
        await actor.Items.UpsertAsync(record with { Name = "After" });
        Assert.True(await actor.Items.DeleteAsync(record.Id));
        Assert.False(await actor.Items.DeleteAsync(record.Id));
        var actions = await history.Where(action => action.ItemId == record.Id).OrderBy(action => action.Date).ToListAsync();
        Assert.Equal(new[] { ActionLogOperation.Created, ActionLogOperation.Replaced, ActionLogOperation.Deleted }, actions.Select(action => action.Operation));
        Assert.All(actions, action => Assert.Equal("skycd.editor", action.PluginId));
        Assert.All(actions, action => Assert.Equal(typeof(CatalogItem), action.ModelType));
        Assert.Equal(3, actions.Select(action => action.Id).Distinct().Count());
        Assert.Throws<NotSupportedException>(() => history.Add(notification));
    }

    [Fact]
    public void ActionLogModelPreservesMicrosecondsAndUtcOffset()
    {
        var date = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(2)).AddTicks(1_234_560);
        var action = new ActionLogItem
        {
            Id = Guid.NewGuid(),
            ModelTypeName = typeof(CatalogItem).AssemblyQualifiedName!,
            ItemId = "entry",
            CollectionName = "items",
            Date = date,
            Operation = ActionLogOperation.Created
        };
        var json = SkyCD.Plugin.Runtime.Storage.PluginModelSerializer.Serialize(action, typeof(ActionLogItem));
        var restored = SkyCD.Plugin.Runtime.Storage.PluginModelSerializer.Deserialize<ActionLogItem>(json);

        Assert.Equal(date, restored.Date);
        Assert.Equal(date.Offset, restored.Date.Offset);
        Assert.Equal(123456L, restored.Date.Ticks % TimeSpan.TicksPerSecond / 10);
    }

    [Theory]
    [InlineData("SkyCD.Documents")]
    [InlineData("SkyCD.Core")]
    public void ActionLogResolvesDocumentTypesFromBeforeAssemblyConsolidation(string assemblyName)
    {
        using var context = new TestContext();
        var history = context.ActionLog;
        using var releaseHistory = (IDisposable)history;
        var id = Guid.NewGuid();
        using var document = new MutableDocument(id.ToString("N"));
        document.SetJSON($$"""
            {
                "id": "{{id}}",
                "model_type": "SkyCD.Documents.CatalogDocument, {{assemblyName}}, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "item_id": "entry",
                "collection_name": "catalog"
            }
            """);
        ActionLogStore.Open(context.Catalog.Collection.Database).Save(document);

        Assert.Equal(typeof(CatalogDocument), history.FindById(id)!.ModelType);
        Assert.Equal(id, Assert.Single(history.Where(action => action.ModelType == typeof(CatalogDocument))).Id);
        Assert.DoesNotContain(history.Where(action => action.ModelType != typeof(CatalogDocument)), action => action.Id == id);
    }

    [Fact]
    public void CatalogActionLogRecordsCommittedChangesOnly()
    {
        using var context = new TestContext();
        var repository = context.Catalog;
        var database = repository.Collection.Database;
        var record = new CatalogDocument { Id = "audit-item", Name = "Original" };
        using (ActionLogStore.BeginPluginAction("skycd.first"))
        {
            repository.Save(record.Id, record);
            repository.Save(record.Id, record);
            Assert.Throws<OperationCanceledException>(() => DatabaseGate.InBatch(database, () =>
            {
                repository.Save(record.Id, new CatalogDocument { Id = record.Id, Name = "Rolled back" });
                throw new OperationCanceledException();
            }));
        }
        using (ActionLogStore.BeginPluginAction("skycd.second"))
        {
            Assert.True(repository.Delete(record.Id));
            Assert.False(repository.Delete(record.Id));
        }

        using var query = database.CreateQuery($"SELECT plugin_id, operation, model_type FROM {ActionLogStore.CollectionName} WHERE item_id = 'audit-item' ORDER BY date");
        using var results = query.Execute();
        var actions = results.AllResults();
        Assert.Collection(actions,
            insert =>
            {
                Assert.Equal("skycd.first", insert.GetString("plugin_id"));
                Assert.Equal(nameof(ActionLogOperation.Created), insert.GetString("operation"));
                Assert.Equal(typeof(CatalogItem).AssemblyQualifiedName, insert.GetString("model_type"));
            },
            delete =>
            {
                Assert.Equal("skycd.second", delete.GetString("plugin_id"));
                Assert.Equal(nameof(ActionLogOperation.Deleted), delete.GetString("operation"));
                Assert.Equal(typeof(CatalogItem).AssemblyQualifiedName, delete.GetString("model_type"));
            });
    }

    [Fact]
    public void CatalogActionLogIncludesCatalogProperties()
    {
        using var context = new TestContext();
        var properties = (CatalogPropertiesDocumentRepository)context.Repositories.For<CatalogPropertiesDocument>();
        properties.Replace(new SkyCD.Documents.Collections.PropertiesCollection { ["audit_value"] = "test" });

        var database = context.Catalog.Collection.Database;
        using var query = database.CreateQuery($"SELECT collection_name, model_type, plugin_id, operation FROM {ActionLogStore.CollectionName} WHERE collection_name = $properties");
        query.Parameters = new Couchbase.Lite.Query.Parameters()
            .SetString("properties", properties.Collection.Name);
        using var results = query.Execute();
        var actions = results.AllResults();
        Assert.Single(actions);
        Assert.All(actions, action => Assert.Null(action.GetString("plugin_id")));
        Assert.Contains(actions, action => action.GetString("model_type") == typeof(CatalogPropertiesDocument).AssemblyQualifiedName);
    }

    [Fact]
    public async Task CreatingLiveSourceInEmptyCatalogDoesNotCreateLibraryRecord()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);

        var folder = Assert.Single(context.Catalog.GetAll());
        Assert.Equal("Feed", folder.Name);
        Assert.Null(folder.ParentId);
        Assert.Null(context.Catalog.Get("library"));
    }

    [Theory]
    [InlineData(false, "library", true, false)]
    [InlineData(false, "missing", false, true)]
    [InlineData(true, "library", false, false)]
    public async Task InternetAddPipelinePublishesAndRegistersOnlyOnSuccess(bool cancel, string parentId,
        bool expectedSuccess, bool expectedError)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var area = await source.CreateConfigurationAreaAsync("test.feed", null, parentId, null);
        var progress = new AddingProgressDialogViewModel { SourceKind = AddingProgressSourceKind.Internet, CanCancel = true };
        var pipeline = new CatalogAddPipeline(viewModel, progress, () => true);

        var added = await pipeline.RunAsync(token => pipeline.PublishLiveSourceAsync(cancellation =>
        {
            if (cancel)
            {
                progress.Cancel();
            }

            return host.CreateSourceFolderAsync(source, state.Generation, parentId, "Feed", "test.feed",
                area.Configuration, physicalRoot: null, sources, cancellation);
        }, token));
        progress.FinishCancellation();

        Assert.Equal(expectedSuccess, added);
        Assert.Equal(expectedError, progress.HasErrors);
        Assert.False(progress.IsCancellationPending);
        Assert.Empty(pipeline.ScanIssues);
        if (expectedSuccess)
        {
            var folder = Assert.Single(context.Catalog.GetChildrenOf(parentId));
            Assert.Equal("Feed", folder.Name);
            Assert.Equal("test.feed", folder.Properties[CatalogItemProjection.SourceTypeProperty]);
            Assert.Contains(KnownPropertyKeys.LiveSourceConfiguration, folder.Properties.Keys);
            Assert.Equal(folder.Id, Assert.Single(source.Registrations).Id);
        }
        else
        {
            Assert.Empty(context.Catalog.GetChildrenOf("library"));
            Assert.Empty(source.Registrations);
        }
    }

    [Fact]
    public async Task CreatingLiveSourceAtRootDoesNotUseAnExistingRootAsParent()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);

        Assert.NotNull(context.Catalog.Get("library"));
        var folder = Assert.Single(context.Catalog.GetAll(), entry => entry.Name == "Feed");
        Assert.Null(folder.ParentId);
    }

    [Fact]
    public async Task CreatingLiveSourceFolderPersistsSettingsAndRegistersOnlyAfterValidation()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var failures = new List<Exception>();
        var background = new AppBackgroundServiceHost([]);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => failures.Add(exception),
            backgroundServiceHost: background);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?>
        {
            ["filter"] = "documents",
            ["anonymous"] = "false",
            ["port"] = "2121",
            ["tlsMode"] = nameof(TestTlsMode.Explicit),
            ["folders"] = """["INBOX","Receipts"]""",
            ["options"] = """{"limit":25,"collectCodes":true}"""
        };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.CreateSourceFolderAsync(source, state.Generation,
            "library", "Feed", "test.feed", settings, null, sources, cancellation.Token));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(source, state.Generation,
            "missing", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(new TestLiveSource(),
            state.Generation, "library", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        Assert.Empty(context.Catalog.GetChildrenOf("library"));
        Assert.Empty(source.Registrations);

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed", settings,
            null, sources, CancellationToken.None);

        var folder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        Assert.Equal(folder.Id, source.LastFolder?.Id);
        Assert.Equal("test.feed", source.LastFolder?.SourceType);
        var model = Assert.IsAssignableFrom<ILiveSourceConfigurationModel>(source.LastFolder!.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Equal(source.ConfigurationModelType, model.GetType());
        Assert.Same(model, CatalogItemProjection.ReadSourceConfiguration(model, source.ConfigurationModelType));
        var storedModel = CatalogItemProjection.ReadSourceConfiguration(folder.Properties[KnownPropertyKeys.LiveSourceConfiguration], source.ConfigurationModelType);
        Assert.Equal(source.ConfigurationModelType, storedModel.GetType());
        Assert.True(storedModel.IsEnabled);
        var fields = CatalogItemProjection.ReadSourceConfigurationFields(storedModel);
        Assert.False(Assert.IsType<bool>(fields["anonymous"]));
        Assert.Equal(2121L, Convert.ToInt64(fields["port"]));
        Assert.Equal((long)TestTlsMode.Explicit, Convert.ToInt64(fields["tlsMode"]));
        Assert.Equal(new object?[] { "INBOX", "Receipts" }, Assert.IsAssignableFrom<IEnumerable<object?>>(fields["folders"]));
        var options = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(fields["options"]);
        Assert.Equal(25L, Convert.ToInt64(options["limit"]));
        Assert.True(Assert.IsType<bool>(options["collectCodes"]));
        Assert.Equal("documents", CatalogItemProjection.ReadSourceConfigurationFields(storedModel)["filter"]);
        var writer = Assert.Single(source.Registrations);

        context.Catalog.Delete(folder.Id);
        context.Catalog.InvalidateSnapshot();
        await host.SynchronizeAsync(sources);
        Assert.Equal(writer.Id, Assert.Single(source.Revoked));

        context.Catalog.Save(folder.Id, folder);
        await host.SynchronizeAsync(sources);
        Assert.Equal(2, source.Registrations.Count);
        Assert.NotSame(writer, source.Registrations[1]);

        await background.StopAsync(CancellationToken.None);
        Assert.Equal(source.Registrations.Select(folder => folder.Id), source.Revoked);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task DisabledCaptureSourceDoesNotRegisterUntilItsConfigurationIsEnabled()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestFactoryLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
            new Dictionary<string, string?> { ["isEnabled"] = "false" }, null, sources, CancellationToken.None);
        Assert.Empty(source.Registrations);
        var folder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        var configuration = new Dictionary<string, object?>(CatalogItemProjection.ReadSourceConfigurationFields(folder), StringComparer.Ordinal)
        {
            ["isEnabled"] = true
        };
        folder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
        context.Catalog.Save(folder.Id, folder);
        Assert.True(CatalogItemProjection.IsSourceEnabled(context.Catalog.Get(folder.Id)!));

        await host.SynchronizeAsync(sources);
        Assert.Single(source.Registrations);
    }

    [Fact]
    public async Task CreatingLiveSourceFolderInUnsavedCatalogRejectsAnEarlierGeneration()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestFactoryLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?>();
        var replacedGeneration = state.Generation;
        state.AdvanceGeneration();

        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(source,
            replacedGeneration, null, "Capture", "test.feed", settings, context.MediaDirectory, sources, CancellationToken.None));
        Assert.Empty(context.Catalog.GetAll());
        Assert.Empty(source.Registrations);

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Capture", "test.feed",
            settings, context.MediaDirectory, sources, CancellationToken.None);
        var frame = Path.Combine(context.MediaDirectory, "frame.jpg");
        await File.WriteAllBytesAsync(frame, [42]);
        await UpsertSourceAsync(host, Assert.Single(source.Registrations).Id, new CatalogItem("frame", "frame.jpg", CatalogItemKind.File) { SourceFilePath = frame });

        Assert.Null(viewModel.CurrentCatalogPath);
        Assert.True(viewModel.IsDirtyDocument);
        Assert.Equal("frame.jpg", Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder!.Id)).Name);
    }

    [Fact]
    public async Task PausedCaptureFolderUnregistersAndResumes()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestFactoryLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Front door", "test.feed",
            new Dictionary<string, string?>(), context.MediaDirectory, sources, CancellationToken.None);
        var folder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        var first = Assert.Single(source.Registrations);
        var service = host.ForPlugin("skycd.test");
        var physicalDirectory = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "2026-12-09"));
        var physicalPath = Path.Combine(physicalDirectory.FullName, "Frame.jpg");
        await File.WriteAllBytesAsync(physicalPath, [1, 2, 3]);
        var record = new CatalogItem("frame", "Frame.jpg", CatalogItemKind.File) { SourceFilePath = physicalPath };

        viewModel.SelectedTreeNode = BrowserItemRenameTests.FindNode(viewModel, folder.Id);
        var keepUpdated = Assert.Single(viewModel.TreeContextMenuItems,
            item => item.BuiltInItem?.CommandId == "skycd.keep-updated");
        Assert.True(keepUpdated.IsChecked);
        keepUpdated.Command!.Execute(keepUpdated.CommandParameter);
        Assert.False(CatalogItemProjection.IsSourceEnabled(context.Catalog.Get(folder.Id)!));
        await host.SynchronizeAsync(sources);
        Assert.Equal(first.Id, Assert.Single(source.Revoked));

        keepUpdated = Assert.Single(viewModel.TreeContextMenuItems,
            item => item.BuiltInItem?.CommandId == "skycd.keep-updated");
        Assert.False(keepUpdated.IsChecked);
        keepUpdated.Command!.Execute(keepUpdated.CommandParameter);
        Assert.True(CatalogItemProjection.IsSourceEnabled(context.Catalog.Get(folder.Id)!));
        await host.SynchronizeAsync(sources);
        var second = source.Registrations[1];
        await UpsertSourceAsync(host, second.Id, record);
        var dateFolder = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal("2026-12-09", dateFolder.Name);
        var frame = Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id));
        Assert.Equal("Frame.jpg", frame.Name);
        Assert.Equal(3, frame.Size);
        Assert.Equal(physicalPath, frame.Properties[KnownPropertyKeys.FullName]);
        Assert.Equal(frame.Size, dateFolder.Size);
        Assert.Equal(frame.Size, context.Catalog.Get(folder.Id)!.Size);
        Assert.Equal(frame.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(frame.Id);

        await UpsertSourceAsync(host, second.Id, record);
        Assert.Equal(frame.Id, Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id)).Id);
        Assert.Empty(context.Queue.GetPending());

        viewModel.BeginCatalogLoad();
        try
        {
            await Assert.ThrowsAsync<SourceRecordImportException>(() =>
                UpsertSourceAsync(host, second.Id, record with { Id = "while-loading" }));
        }
        finally
        {
            viewModel.EndCatalogLoad();
        }

        Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id));
        await DeleteSourceAsync(host, second.Id, record.Id);
        Assert.Empty(context.Catalog.GetChildrenOf(dateFolder.Id));
        Assert.Equal(0, context.Catalog.Get(dateFolder.Id)!.Size);
        Assert.Equal(0, context.Catalog.Get(folder.Id)!.Size);
        using var actionsQuery = context.Catalog.Collection.Database.CreateQuery(
            $"SELECT operation, plugin_id FROM {ActionLogStore.CollectionName} WHERE item_id = $id ORDER BY date");
        actionsQuery.Parameters = new Couchbase.Lite.Query.Parameters().SetString("id", frame.Id);
        using var actionResults = actionsQuery.Execute();
        Assert.Collection(actionResults.AllResults(),
            insert =>
            {
                Assert.Equal(nameof(ActionLogOperation.Created), insert.GetString("operation"));
                Assert.Equal("skycd.test", insert.GetString("plugin_id"));
            },
            delete =>
            {
                Assert.Equal(nameof(ActionLogOperation.Deleted), delete.GetString("operation"));
                Assert.Equal("skycd.test", delete.GetString("plugin_id"));
            });
    }

    [Fact]
    public async Task RebindingTheDestinationLimitsSourceFilesToTheNewDirectory()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var destination = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "new")).FullName;
        var settings = new Dictionary<string, string?>();
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Capture", "test.feed",
            settings, context.MediaDirectory, sources, CancellationToken.None);
        var folder = source.LastFolder!;
        var oldToken = Assert.Single(source.Registrations);
        var oldPath = Path.Combine(context.MediaDirectory, "previous.jpg");
        var newPath = Path.Combine(destination, "current.jpg");
        await File.WriteAllBytesAsync(oldPath, [1]);
        await File.WriteAllBytesAsync(newPath, [2]);
        var oldRecord = new CatalogItem("old", "previous.jpg", CatalogItemKind.File) { SourceFilePath = oldPath };
        var newRecord = new CatalogItem("new", "current.jpg", CatalogItemKind.File) { SourceFilePath = newPath };
        var catalog = host.ForPlugin("skycd.test");
        await UpsertSourceAsync(host, oldToken.Id, oldRecord);

        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            viewModel.ChangeLiveSourceDestinationAsync(folder.Id, destination, state.Generation - 1, CancellationToken.None));
        Assert.Single(source.Registrations);

        await viewModel.ChangeLiveSourceDestinationAsync(folder.Id, destination, state.Generation, CancellationToken.None);
        await host.SynchronizeAsync(sources);

        Assert.Equal(oldToken.Id, Assert.Single(source.Revoked));
        var newToken = source.Registrations[1];
        Assert.Equal(destination, source.LastFolder!.Properties[MainWindowViewModel.LiveSourceRoot]);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => UpsertSourceAsync(host, newToken.Id, oldRecord));
        await UpsertSourceAsync(host, newToken.Id, newRecord);
        Assert.Equal(new[] { "current.jpg", "previous.jpg" },
            context.Catalog.GetChildrenOf(folder.Id).Select(entry => entry.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task LiveSourceVirtualPathsStayBelowTheRegisteredFolder()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        var writer = Assert.Single(source.Registrations);
        var service = host.ForPlugin("skycd.test");
        var record = new CatalogItem("asset", "file.txt", CatalogItemKind.File) { Path = "remote/files/file.txt" };

        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            UpsertSourceAsync(host, writer.Id, record with { Path = "../file.txt" }));
        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            UpsertSourceAsync(host, writer.Id, record with { Path = "remote/files/other.txt" }));
        Assert.Empty(context.Catalog.GetChildrenOf(source.LastFolder!.Id));

        await UpsertSourceAsync(host, writer.Id, record);
        var remote = Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder.Id));
        var files = Assert.Single(context.Catalog.GetChildrenOf(remote.Id));
        Assert.Equal("files", files.Name);
        var original = Assert.Single(context.Catalog.GetChildrenOf(files.Id));
        Assert.Equal("file.txt", original.Name);
        Assert.Equal($"{writer.Id}:asset", original.Id);
        Assert.Equal("asset", service.Active.Items.FindById(original.Id)!.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId));
        var moved = record with { Path = "remote/archive/file.txt" };
        await UpsertSourceAsync(host, writer.Id, moved);
        await UpsertSourceAsync(host, writer.Id, moved);
        var archive = Assert.Single(context.Catalog.GetChildrenOf(remote.Id), entry => entry.Name == "archive");
        Assert.Empty(context.Catalog.GetChildrenOf(files.Id));
        Assert.Equal(original.Id, Assert.Single(context.Catalog.GetChildrenOf(archive.Id)).Id);
        await DeleteSourceAsync(host, writer.Id, "asset");
        Assert.Empty(context.Catalog.GetChildrenOf(archive.Id));
    }

    [Fact]
    public async Task LiveTransferUsesTheRegisteredSourceAndRejectsCrossFolderAndStaleRecords()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestFileLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?>();

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "First", "test.feed",
            settings, null, sources, CancellationToken.None);
        var first = source.LastFolder!;
        var firstToken = Assert.Single(source.Registrations);
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Second", "test.feed",
            settings, null, sources, CancellationToken.None);
        var second = source.LastFolder!;
        var transferPath = $"/{first.Id}/reports/asset.txt";
        await UpsertSourceAsync(host, firstToken.Id, new CatalogItem(transferPath, "asset.txt", CatalogItemKind.File) { Path = "reports/asset.txt" });
        var directory = Assert.Single(context.Catalog.GetChildrenOf(first.Id));
        var entry = Assert.Single(context.Catalog.GetChildrenOf(directory.Id));
        var download = Assert.IsType<InternetSourceFile>(viewModel.GetInternetSourceFile(entry.Id));
        Assert.True(download.CanDrop);
        using var stream = new MemoryStream();

        Assert.True(await host.LiveSourceFileExistsAsync(download, CancellationToken.None));
        source.FileExists = false;
        Assert.False(await host.LiveSourceFileExistsAsync(download, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.LiveSourceFileExistsAsync(download, new CancellationToken(true)));
        source.FileExists = true;
        await host.CopyLiveSourceFileAsync(download, stream, CancellationToken.None);

        Assert.Equal(transferPath, source.CopiedPath);
        Assert.Equal([42], stream.ToArray());
        var wrongFolder = Assert.IsType<CatalogDocument>(context.Catalog.Get(second.Id));
        await Assert.ThrowsAsync<InvalidLiveSourceRegistrationException>(() =>
            host.CopyLiveSourceFileAsync(download with { Source = wrongFolder }, stream, CancellationToken.None));

        state.Attach(null);
        await Assert.ThrowsAsync<InvalidLiveSourceRegistrationException>(() =>
            host.CopyLiveSourceFileAsync(download, stream, CancellationToken.None));
    }

    [Fact]
    public async Task LiveSourceTasksStartAfterRegistrationAndStopBeforeUnregistration()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var task = new RecordingFolderTask();
        var source = new TestLiveSource { FolderTask = task };
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.SynchronizeAsync(sources);
        await host.SynchronizeAsync([]);

        Assert.Equal(1, task.Runs);
        Assert.True(task.Stopped.Task.IsCompletedSuccessfully);
        Assert.Equal(Assert.Single(source.Registrations).Id, Assert.Single(source.Revoked));
    }

    private sealed class RecordingFolderTask : SkyCD.SDK.Plugins.IBackgroundTask
    {
        public int RescheduleInterval => 0;
        public int Runs { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Runs++;
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                Stopped.TrySetResult();
            }
        }
    }

    [Fact]
    public async Task LiveSourceCanUpdateProtectedStateOnItsOwnFolderWithoutChangingPlacement()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = "test-live-folder-password";
            await host.CreateSourceFolderAsync(source, state.Generation, "library", "Inbox", "test.feed",
                new Dictionary<string, string?>(), null, sources, CancellationToken.None);
            var folder = source.LastFolder!;
            var service = host.ForPlugin("skycd.test");
            var writer = Assert.Single(source.Registrations);
            var change = folder with
            {
                Name = "Different title",
                ParentId = null,
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
                {
                    [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
                    {
                        ["review_state"] = "reviewed",
                        ["skycd.test_credentials"] = "private state"
                    }
                }
            };
            await UpsertSourceAsync(host, writer.Id, change);
            var saved = context.Catalog.Get(folder.Id)!;
            Assert.Equal("Inbox", saved.Name);
            Assert.Equal("library", saved.ParentId);
            Assert.Equal("reviewed", CatalogItemProjection.ReadSourceConfigurationFields(saved)["review_state"]);
            Assert.True(CatalogPropertyProtection.IsEncrypted(CatalogItemProjection.ReadSourceConfigurationFields(saved)["skycd.test_credentials"]));
            Assert.Empty(context.Queue.GetPending());

            await UpsertSourceAsync(host, writer.Id, change with
            {
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
                {
                    [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?> { ["review_state"] = null }
                }
            });
            Assert.False(CatalogItemProjection.ReadSourceConfigurationFields(context.Catalog.Get(folder.Id)!).ContainsKey("review_state"));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task LiveSourceUpsertProtectsDeclaredSecretsBeforeTheyReachSnapshots()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource { ProtectOptions = true };
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var service = host.ForPlugin("skycd.test");
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = "test-live-source-password";
            await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
                new Dictionary<string, string?>
                {
                    ["live_secret"] = "source credentials",
                    ["username"] = "reader",
                    ["password"] = "connection password",
                    ["port"] = "2121",
                    ["options"] = """{"limit":25,"collectCodes":true}"""
                }, null, sources, CancellationToken.None);
            var configuration = CatalogItemProjection.ReadSourceConfigurationFields(source.LastFolder!.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
            Assert.Equal("source credentials", configuration["live_secret"]);
            Assert.Equal("reader", configuration["username"]);
            Assert.Equal("connection password", configuration["password"]);
            Assert.Equal(2121L, Convert.ToInt64(configuration["port"]));
            var options = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(configuration["options"]);
            Assert.Equal(25L, Convert.ToInt64(options["limit"]));
            var storedFields = CatalogItemProjection.ReadSourceConfigurationFields(context.Catalog.Get(source.LastFolder.Id)!);
            Assert.True(CatalogPropertyProtection.IsEncrypted(storedFields["live_secret"]));
            Assert.True(CatalogPropertyProtection.IsEncrypted(storedFields["username"]));
            Assert.True(CatalogPropertyProtection.IsEncrypted(storedFields["password"]));
            Assert.True(CatalogPropertyProtection.IsEncrypted(storedFields["options"]));
            var publicFolder = Assert.IsType<CatalogItem>(await service.Active.Items.FindByIdAsync(source.LastFolder.Id));
            var publicFields = CatalogItemProjection.ReadSourceConfigurationFields(publicFolder.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
            Assert.False(publicFields.ContainsKey("live_secret"));
            Assert.False(publicFields.ContainsKey("username"));
            Assert.False(publicFields.ContainsKey("password"));
            Assert.False(publicFields.ContainsKey("options"));
            Assert.Equal(2121L, Convert.ToInt64(publicFields["port"]));
            await UpsertSourceAsync(host, Assert.Single(source.Registrations).Id, source.LastFolder with
            {
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
                {
                    [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
                    {
                        ["options"] = System.Text.Json.JsonSerializer.SerializeToElement(new TestLiveSource.TestOptions(50, false), System.Text.Json.JsonSerializerOptions.Web)
                    }
                }
            });
            var updated = context.Catalog.Get(source.LastFolder.Id)!;
            Assert.True(CatalogPropertyProtection.IsEncrypted(CatalogItemProjection.ReadSourceConfigurationFields(updated)["options"]));
            var rehydrated = CatalogItemProjection.ReadLiveSourceFolder(updated, source.ConfigurationModelType);
            var updatedOptions = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(CatalogItemProjection.ReadSourceConfigurationFields(rehydrated.Properties[KnownPropertyKeys.LiveSourceConfiguration])["options"]);
            Assert.Equal(50L, Convert.ToInt64(updatedOptions["limit"]));

            await UpsertSourceAsync(host, Assert.Single(source.Registrations).Id, new CatalogItem("product", "Product", CatalogItemKind.File)
            {
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["live_secret"] = "license key" }
            });

            var stored = Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder!.Id));
            Assert.True(CatalogPropertyProtection.IsEncrypted(stored.Properties["live_secret"]));
            Assert.Equal("license key", CatalogPropertyProtection.Read("live_secret", stored.Properties["live_secret"]));
            var read = Assert.Single(await service.Active.Items.GetAll().ToArrayAsync(), record => record.Id == stored.Id);
            Assert.False(read.Properties.ContainsKey("live_secret"));
            var lookup = Assert.IsType<CatalogItem>(await service.Active.Items.FindByIdAsync(stored.Id));
            Assert.Equal(read.ParentId, lookup.ParentId);
            Assert.False(lookup.Properties.ContainsKey("live_secret"));
            Assert.Null(await service.Active.Items.FindByIdAsync("missing-record"));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task LiveSourceReplacementRegistersTheLoadedFolder()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var failures = new List<Exception>();
        var changes = new List<(OpenCatalogChange Change, int Registrations)>();
        state.Changed += (_, change) => changes.Add((change, source.Registrations.Count));
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => failures.Add(exception));
        var service = host.ForPlugin("skycd.test");
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.Active.Items.ReplaceAsync(AsyncEnumerable.Empty<CatalogItem>()));

        var root = new CatalogItem("library", "Library", CatalogItemKind.Folder);
        var folder = new CatalogItem("feed", "Feed", CatalogItemKind.Folder)
        {
            ParentId = root.Id,
            SourceType = "test.feed"
        };
        await host.ReplaceAsync(new[] { root, folder }.ToAsyncEnumerable(), sources, CancellationToken.None);
        Assert.Equal((OpenCatalogChange.Changed, 1), Assert.Single(changes));
        var first = Assert.Single(source.Registrations);
        Assert.Equal(folder.Id, source.LastFolder?.Id);
        var snapshot = service.Active.Items.GetAll();

        var entry = new CatalogItem("one", "New record", CatalogItemKind.File) { ParentId = root.Id };
        await UpsertSourceAsync(host, first.Id, entry);
        var inserted = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal(inserted.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(inserted.Id);
        await UpsertSourceAsync(host, first.Id, entry with { Name = "Updated record" });
        Assert.Equal(inserted.Id, Assert.Single(context.Catalog.GetChildrenOf(folder.Id)).Id);
        Assert.Empty(context.Queue.GetPending());
        Assert.Equal(2, (await snapshot.ToArrayAsync()).Length);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.ReplaceAsync(new[] { root }.ToAsyncEnumerable(), sources, cancelled.Token));
        Assert.Empty(source.Revoked);
        Assert.NotNull(context.Catalog.Get(inserted.Id));

        var orphan = folder with { ParentId = "missing" };
        await Assert.ThrowsAsync<InvalidCatalogItemStreamException>(() =>
            host.ReplaceAsync(new[] { root, orphan }.ToAsyncEnumerable(), sources, CancellationToken.None));
        Assert.Empty(source.Revoked);
        Assert.NotNull(context.Catalog.Get(inserted.Id));

        await host.ReplaceAsync(new[] { root, folder }.ToAsyncEnumerable(), sources, CancellationToken.None);
        Assert.Equal(new[] { (OpenCatalogChange.Changed, 1), (OpenCatalogChange.Changed, 2) }, changes);
        Assert.Equal(first.Id, Assert.Single(source.Revoked));
        Assert.Equal(2, source.Registrations.Count);
        Assert.Empty(context.Catalog.GetChildrenOf(folder.Id));
        Assert.False(await DeleteSourceAsync(host, first.Id, entry.Id));

        var options = (AppOptionsDocumentRepository)context.Repositories.For<AppOptionsDocument>();
        var preferences = options.GetOrCreateAppOptions();
        preferences.IncludeMetadata = false;
        options.Save(AppOptionsDocument.DocumentId, preferences);
        await UpsertSourceAsync(host, source.Registrations[1].Id, entry);
        Assert.Empty(context.Queue.GetPending());
        await DeleteSourceAsync(host, source.Registrations[1].Id, entry.Id);
        Assert.Empty(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Empty(failures);
    }

    [Fact]
    public async Task DocumentLookupAwaitsTheDatabaseAndHonorsCancellation()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var service = host.ForPlugin("skycd.test");
        var gateHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseGate = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var holder = Task.Run(() => DatabaseGate.Run(context.Catalog.Collection.Database, () =>
        {
            gateHeld.SetResult();
            Assert.True(releaseGate.Wait(TimeSpan.FromSeconds(5)));
        }));

        try
        {
            await gateHeld.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var lookup = service.Active.Items.FindByIdAsync("library", cancellation.Token);
            Assert.False(lookup.IsCompleted);
            cancellation.Cancel();
            releaseGate.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
        }
        finally
        {
            releaseGate.Set();
            await holder;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshUpdatesOnlyTheViewedSourceAndUnlocksTheView(bool fails)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        viewModel.AttachOpenCatalogState(state, host);
        var source = new TestRefreshableLiveSource();
        (string PluginId, ILiveSourceCapability Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "First", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        var first = source.LastFolder!;
        var firstToken = Assert.Single(source.Registrations);
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Second", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        await UpsertSourceAsync(host, firstToken.Id, new CatalogItem($"/{first.Id}/reports/old.txt", "old.txt", CatalogItemKind.File) { Path = "reports/old.txt" });
        var directory = Assert.Single(context.Catalog.GetChildrenOf(first.Id));
        var sourceFolder = Assert.IsType<CatalogDocument>(context.Catalog.Get(first.Id));
        context.Catalog.Save(first.Id, sourceFolder.WithName("Current source name"));
        viewModel.SelectedTreeNode = Flatten(viewModel.TreeNodes).Single(node => node.Key == "library");
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.False(source.Started.Task.IsCompleted);

        viewModel.SelectedTreeNode = Flatten(viewModel.TreeNodes).Single(node => node.Key == directory.Id);
        viewModel.IsStatusBarVisible = false;
        var progressReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.ProgressValue) && viewModel.ProgressValue == 42)
            {
                progressReported.TrySetResult();
            }
        };

        var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await progressReported.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsCatalogInteractionEnabled);
        Assert.True(viewModel.IsStatusBarShown);
        Assert.True(viewModel.IsProgressVisible);
        var refreshedFolder = Assert.IsType<CatalogItem>(source.RefreshedFolder);
        Assert.Equal(first.Id, refreshedFolder.Id);
        Assert.Equal(first.ParentId, refreshedFolder.ParentId);
        Assert.Equal("Current source name", refreshedFolder.Name);
        Assert.Equal(firstToken.Id, source.RefreshedFolderId);

        var newFile = new CatalogDocument
        {
            Id = "refreshed-file",
            Name = "new.txt",
            ParentId = directory.Id,
            Type = CatalogDocumentType.File
        };
        context.Catalog.Save(newFile.Id, newFile);
        if (fails)
        {
            source.Finished.SetException(new IOException("The source could not be refreshed."));
        }
        else
        {
            source.Finished.SetResult();
        }
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(directory.Id, viewModel.SelectedTreeNode?.Key);
        Assert.Contains(viewModel.BrowserItems, entry => entry.Id == newFile.Id);
        Assert.True(viewModel.IsCatalogInteractionEnabled);
        Assert.False(viewModel.IsProgressVisible);
        Assert.False(viewModel.IsStatusBarShown);
    }

    private static IEnumerable<BrowserTreeNode> Flatten(IEnumerable<BrowserTreeNode> nodes) =>
        nodes.SelectMany(node => Flatten(node.Children).Prepend(node));

    private sealed class TestRefreshableLiveSource : TestLiveSource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CatalogItem? RefreshedFolder { get; private set; }
        public string? RefreshedFolderId { get; private set; }

        public override Task RefreshAsync(CatalogItem folder, IProgress<int>? progress,
            CancellationToken cancellationToken)
        {
            RefreshedFolder = folder;
            RefreshedFolderId = folder.Id;
            progress?.Report(42);
            Started.SetResult();
            return Finished.Task.WaitAsync(cancellationToken);
        }
    }

    private abstract class TestLiveSourceBase : ILiveSourceCapability, SkyCD.SDK.Database.Catalog.Properties.Security.IHasSecretProperties
    {
        public System.Type ConfigurationModelType => typeof(TestConfiguration);
        private sealed class TestConfiguration : ILiveSourceConfigurationModel
        {
            public bool IsEnabled { get; init; } = true;

            public bool Anonymous { get; init; } = true;

            public int Port { get; init; }

            public TestTlsMode TlsMode { get; init; }

            public IReadOnlyList<string> Folders { get; init; } = [];

            public TestOptions Options { get; init; } = new();

            public string? Username { get; init; }

            public string? Password { get; init; }

            [System.Text.Json.Serialization.JsonExtensionData]
            public Dictionary<string, System.Text.Json.JsonElement>? Settings { get; init; }
        }
        public sealed record TestOptions(int Limit = 0, bool CollectCodes = false);


        public Task<ILiveSourceConfigurationArea> CreateConfigurationAreaAsync(string folderType, string? catalogPath,
            string? catalogParentId, ILiveSourceConfigurationModel? initialConfiguration, CancellationToken cancellationToken = default) =>
            Task.FromResult<ILiveSourceConfigurationArea>(new SkyCD.TestSupport.TestLiveSourceArea(() => new object(), initialConfiguration ?? new TestConfiguration()));

        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.feed"];

        public bool ProtectOptions { get; init; }

        public string[] SecretPropertiesNames =>
            ["live_secret", $"{KnownPropertyKeys.LiveSourceConfiguration}.live_secret", $"{KnownPropertyKeys.LiveSourceConfiguration}.skycd.test_credentials",
                $"{KnownPropertyKeys.LiveSourceConfiguration}.username", $"{KnownPropertyKeys.LiveSourceConfiguration}.password",
                ..(ProtectOptions ? new[] { $"{KnownPropertyKeys.LiveSourceConfiguration}.options" } : [])];

        public List<CatalogItem> Registrations { get; } = [];

        public List<string> Revoked { get; } = [];

        public RecordingFolderTask? FolderTask { get; init; }

        public IReadOnlyList<SkyCD.SDK.Plugins.IBackgroundTask> CreateBackgroundTasks(
            CatalogItem folder)
        {
            Assert.Contains(folder, Registrations);
            return FolderTask is { } task ? [task] : [];
        }

        public CatalogItem? LastFolder { get; private set; }

        public Task RegisterAsync(CatalogItem folder, CancellationToken cancellationToken)
        {
            LastFolder = folder;
            Registrations.Add(folder);
            return Task.CompletedTask;
        }

        public virtual Task RefreshAsync(CatalogItem folder, IProgress<int>? progress,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UnregisterAsync(string folderId, CancellationToken cancellationToken)
        {
            if (FolderTask is { } task)
            {
                Assert.True(task.Stopped.Task.IsCompletedSuccessfully);
            }

            Revoked.Add(folderId);
            return Task.CompletedTask;
        }
    }

    private enum TestTlsMode { None, Explicit }

    private sealed class TestFactoryLiveSource : TestLiveSourceBase, IFactorySourceCapability;

    private class TestLiveSource : TestLiveSourceBase, IInternetSourceCapability
    {
        public virtual Task<bool> ExistsAsync(CatalogItem item, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public virtual Task DownloadAsync(CatalogItem item, Stream destination, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class TestFileLiveSource : TestLiveSource
    {
        public string? CopiedPath { get; private set; }
        public bool FileExists { get; set; } = true;

        public override Task<bool> ExistsAsync(CatalogItem item, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal("reports/asset.txt", item.Path);
            return Task.FromResult(FileExists);
        }

        public override Task DownloadAsync(CatalogItem item, Stream destination, CancellationToken cancellationToken = default)
        {
            CopiedPath = item.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId);
            return destination.WriteAsync(new byte[] { 42 }, cancellationToken).AsTask();
        }
    }

    private static async Task UpsertSourceAsync(CatalogServiceHost host, string folderId, CatalogItem record)
    {
        using var catalog = host.ForPlugin("skycd.test").Active;
        await catalog.Items.UpsertAsync(record.Kind == CatalogItemKind.Folder ? record : record with
        {
            Id = $"{folderId}:{record.Id}",
            ParentId = folderId,
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(record.Properties)
            {
                [KnownPropertyKeys.LiveSourceRecordId] = record.Id
            }
        });
    }

    private static async Task<bool> DeleteSourceAsync(CatalogServiceHost host, string folderId, string sourceRecordId)
    {
        using var catalog = host.ForPlugin("skycd.test").Active;
        return await catalog.Items.DeleteAsync($"{folderId}:{sourceRecordId}");
    }

    private sealed class TestContext : IDisposable
    {
        private readonly Container container = new();
        private readonly TestWorkspace workspace = new();

        public TestContext()
        {
            // macOS may expose the temporary directory through a symlink such as /var.
            MediaDirectory = ResolveWorkspacePath(new DirectoryInfo(workspace.Root));
            HostDatabaseSetup.RegisterServices(container);
            Repositories = container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)Repositories.For<CatalogDocument>();
            Queue = (CaptureMetadataQueueRepository)Repositories.For<CaptureMetadataQueueDocument>();
            Catalog.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        }

        public IActionLogCollection ActionLog => container.Resolve<IActionLogCollection>();
        public RepositoryManager Repositories { get; }
        public CatalogDocumentRepository Catalog { get; }
        public CaptureMetadataQueueRepository Queue { get; }
        public string MediaDirectory { get; }
        public string CatalogPath => Path.Combine(MediaDirectory, "purchases.scd");
        public MainWindowViewModel CreateViewModel() => new(Repositories) { CurrentCatalogPath = CatalogPath };

        private static string ResolveWorkspacePath(DirectoryInfo directory)
        {
            if (directory.Parent is not { } parent)
                return directory.FullName;
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 &&
                directory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target)
                return ResolveWorkspacePath(target);
            return Path.Combine(ResolveWorkspacePath(parent), directory.Name);
        }

        public void Dispose()
        {
            try { container.Resolve<DatabaseManager>().GetDatabase().Close(); }
            catch (Exception exception) when (exception is CouchbaseException or InvalidOperationException) { }
            container.Dispose();
            workspace.Dispose();
        }
    }
}
