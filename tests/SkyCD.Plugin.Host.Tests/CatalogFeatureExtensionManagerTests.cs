using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.Plugin.Host.Catalog;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Host.Tests;

public class CatalogFeatureExtensionManagerTests
{
    private static CatalogItem Entry(string id = "1") =>
        new(id, "name", CatalogItemKind.File) { Path = "a/b", Size = 1 };

    [Fact]
    public void GetDetailsColumns_DeduplicatesByKeyAndOrders()
    {
        var a = new FakeFeatureCapability(columns:
        [
            new DetailsColumnContribution("b", "B", 2, _ => null),
            new DetailsColumnContribution("a", "A", 1, _ => null)
        ]);
        var b = new FakeFeatureCapability(columns:
        [
            new DetailsColumnContribution("a", "dup", 5, _ => null),
            new DetailsColumnContribution("c", "C", 0, _ => null)
        ]);

        var manager = new CatalogFeatureExtensionManager([a, b]);
        var columns = manager.GetDetailsColumns();

        Assert.Equal(new[] { "c", "a", "b" }, columns.Select(static column => column.Key).ToArray());
    }

    [Fact]
    public void GetDecorations_ConcatenatesAcrossPlugins()
    {
        var a = new FakeFeatureCapability(decorations: [new EntryDecoration("1", "x", null, null, false)]);
        var b = new FakeFeatureCapability(decorations: [new EntryDecoration("2", "y", null, null, true)]);

        var manager = new CatalogFeatureExtensionManager([a, b]);
        var decorations = manager.GetDecorations([Entry("1"), Entry("2")]);

        Assert.Equal(2, decorations.Count);
    }

    [Fact]
    public void GetDetailsColumns_IsolatesFailingPlugin()
    {
        var failing = new FakeFeatureCapability(columnsError: true);
        var healthy = new FakeFeatureCapability(columns: [new DetailsColumnContribution("k", "K", 0, _ => null)]);

        var manager = new CatalogFeatureExtensionManager([failing, healthy]);
        var columns = manager.GetDetailsColumns();

        Assert.Single(columns);
        Assert.Equal("k", columns[0].Key);
    }

    [Fact]
    public void DataChanged_ForwardsFromCapability()
    {
        var capability = new FakeFeatureCapability();
        var manager = new CatalogFeatureExtensionManager([capability]);
        var raised = false;
        manager.DataChanged += (_, _) => raised = true;

        capability.RaiseDataChanged();

        Assert.True(raised);
    }

    [Fact]
    public async Task ExecuteEntryCommand_RoutesToOwningPlugin()
    {
        var capability = new FakeFeatureCapability(
            commands: [new EntryCommandContribution("x", "X", 0)],
            commandResult: true);
        var manager = new CatalogFeatureExtensionManager([capability]);

        Assert.True(await manager.ExecuteEntryCommandAsync("x", Entry()));
        Assert.False(await manager.ExecuteEntryCommandAsync("unknown", Entry()));
    }

    [Fact]
    public async Task ExecuteEntryCommand_IsolatesFailingPlugin()
    {
        var capability = new FakeFeatureCapability(
            commands: [new EntryCommandContribution("x", "X", 0)],
            commandError: true);
        var manager = new CatalogFeatureExtensionManager([capability]);

        Assert.False(await manager.ExecuteEntryCommandAsync("x", Entry()));
    }

    [Fact]
    public void GetToolbars_OnlyExposesCommandsWithOneOwner()
    {
        var organizer = new FakeFeatureCapability(
            commands: [new("organize.open", "Open", 0), new("organize.sort", "Sort", 1)],
            toolbars: [new("organize", "Organize", 0,
                [new("organize.open", "open"), new("organize.sort", "sort")])]);
        var browser = new FakeFeatureCapability(
            commands: [new("Organize.Open", "Open", 0), new("browse.back", "Back", 1)],
            toolbars: [new("browse", "Browse", 1,
                [new("Organize.Open", "open"), new("browse.back", "back")])]);

        var manager = new CatalogFeatureExtensionManager([organizer, browser]);

        var toolbars = manager.GetToolbars();
        Assert.Equal("organize.sort", Assert.Single(toolbars[0].Buttons).CommandId);
        Assert.Equal("browse.back", Assert.Single(toolbars[1].Buttons).CommandId);
        Assert.Equal("organize.sort", Assert.Single(manager.GetToolbarCommands("organize")).Command.CommandId);
        Assert.Equal("browse.back", Assert.Single(manager.GetToolbarCommands("browse")).Command.CommandId);
    }

    [Fact]
    public void GetEntryDetailsTabs_DeduplicatesByKeyAndOrders()
    {
        var a = new FakeFeatureCapability(tabs:
        [
            Tab("b", 2),
            Tab("a", 1)
        ]);
        var b = new FakeFeatureCapability(tabs:
        [
            Tab("a", 5),
            Tab("c", 0)
        ]);

        var manager = new CatalogFeatureExtensionManager([a, b]);
        var tabs = manager.GetEntryDetailsTabs(Entry());

        Assert.Equal(new[] { "c", "a", "b" }, tabs.Select(static tab => tab.Key).ToArray());
    }

    [Fact]
    public void DetailsTabRequested_ForwardsFromCapability()
    {
        var capability = new FakeFeatureCapability();
        var manager = new CatalogFeatureExtensionManager([capability]);
        EntryDetailsTabRequestEventArgs? request = null;
        manager.DetailsTabRequested += (_, args) => request = args;

        capability.RaiseDetailsTabRequested(new EntryDetailsTabRequestEventArgs("1", "tab"));

        Assert.NotNull(request);
        Assert.Equal("1", request.EntryId);
        Assert.Equal("tab", request.TabKey);
    }

    private static EntryDetailsTabContribution Tab(string key, int order) =>
        new(key, key.ToUpperInvariant(), order, () => new EntryDetailsTab(() => new object()));

    private sealed class FakeFeatureCapability(
        IReadOnlyList<EntryDecoration>? decorations = null,
        IReadOnlyList<DetailsColumnContribution>? columns = null,
        IReadOnlyList<AdvancedSearchFieldContribution>? searchFields = null,
        IReadOnlyList<EntryCommandContribution>? commands = null,
        IReadOnlyList<EntryDetailsTabContribution>? tabs = null,
        bool columnsError = false,
        bool commandError = false,
        bool commandResult = false,
        IReadOnlyList<ToolbarContribution>? toolbars = null) : ICatalogFeaturePluginCapability
    {
        public event EventHandler? DataChanged;

        public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

        public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogItem> entries) =>
            decorations ?? [];

        public IReadOnlyList<DetailsColumnContribution> DetailsColumns
        {
            get
            {
                if (columnsError)
                {
                    throw new InvalidOperationException("boom");
                }

                return columns ?? [];
            }
        }

        public IReadOnlyList<AdvancedSearchFieldContribution> AdvancedSearchFields => searchFields ?? [];

        public IReadOnlyList<EntryCommandContribution> EntryCommands => commands ?? [];
        public IReadOnlyList<ToolbarContribution> Toolbars => toolbars ?? [];

        public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogItem entry) => tabs ?? [];

        public Task<bool> ExecuteEntryCommandAsync(
            string commandId, CatalogItem entry, CancellationToken cancellationToken = default)
        {
            if (commandError)
            {
                throw new InvalidOperationException("boom");
            }

            return Task.FromResult(commandResult);
        }

        public void RaiseDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

        public void RaiseDetailsTabRequested(EntryDetailsTabRequestEventArgs args) =>
            DetailsTabRequested?.Invoke(this, args);
    }
}
