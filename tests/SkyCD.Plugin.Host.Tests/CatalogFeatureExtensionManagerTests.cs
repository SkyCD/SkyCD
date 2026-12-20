using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Exceptions;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.TestSupport;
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
            new TestColumn("b", "B", 2),
            new TestColumn("a", "A", 1)
        ]);
        var b = new FakeFeatureCapability(columns:
        [
            new TestColumn("a", "dup", 5),
            new TestColumn("c", "C", 0)
        ]);

        var manager = new CatalogFeatureExtensionManager([a, b]);
        var columns = manager.GetDetailsColumns();

        Assert.Equal(new[] { "c", "a", "b" }, columns.Select(static column => column.Key).ToArray());
    }

    [Fact]
    public void GetDecorations_ConcatenatesAcrossPlugins()
    {
        var a = new FakeFeatureCapability(decorations: [new TestDecoration("1", "x", false)]);
        var b = new FakeFeatureCapability(decorations: [new TestDecoration("2", "y", true)]);

        var manager = new CatalogFeatureExtensionManager([a, b]);
        var decorations = manager.GetDecorations([Entry("1"), Entry("2"), Entry("unsupported")]);

        Assert.Collection(decorations,
            decoration => Assert.Equal(new AppliedCatalogItemDecoration("1", "x", null, "1", false), decoration),
            decoration => Assert.Equal(new AppliedCatalogItemDecoration("2", "y", null, "2", true), decoration));
    }

    [Fact]
    public void GetDecorations_CapturesMetadataBeforeEvaluatingAnotherItem()
    {
        var capability = new FakeFeatureCapability(decorations: [new ItemNameDecoration()]);
        var manager = new CatalogFeatureExtensionManager([capability]);

        var decorations = manager.GetDecorations([Entry("1"), Entry("2"), Entry("unsupported")]);

        Assert.Equal(new[] { "1", "2" }, decorations.Select(decoration => decoration.Tooltip));
    }

    [Fact]
    public void GetDecorations_IsolatesFailingPlugin()
    {
        var failing = new FakeFeatureCapability(decorations: [new ItemNameDecoration(throwOnSupport: true)]);
        var healthy = new FakeFeatureCapability(decorations: [new TestDecoration("1", "x", false)]);
        var manager = new CatalogFeatureExtensionManager([failing, healthy]);

        Assert.Equal("1", Assert.Single(manager.GetDecorations([Entry()])).EntryId);
    }

    [Fact]
    public void GetDetailsColumns_IsolatesFailingPlugin()
    {
        var failing = new FakeFeatureCapability(columnsError: true);
        var healthy = new FakeFeatureCapability(columns: [new TestColumn("k", "K", 0)]);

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
    public void GetToolbars_OnlyExposesCommandsWithOneOwner()
    {
        var organizer = new FakeFeatureCapability(
            commands: [new("organize.open", "Open", Order: 0), new("organize.sort", "Sort", Order: 1)],
            toolbars: [new("organize", "Organize", 0,
                [new("organize.open", "open"), new("organize.sort", "sort")])]);
        var browser = new FakeFeatureCapability(
            commands: [new("Organize.Open", "Open", Order: 0), new("browse.back", "Back", Order: 1)],
            toolbars: [new("browse", "Browse", 1,
                [new("Organize.Open", "open"), new("browse.back", "back")])]);

        var manager = new CatalogFeatureExtensionManager([organizer, browser]);

        var toolbars = manager.GetToolbars(new MenuExtensionManager([organizer, browser]));
        Assert.Equal("organize.sort", Assert.Single(toolbars[0].Buttons).CommandId);
        Assert.Equal("browse.back", Assert.Single(toolbars[1].Buttons).CommandId);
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
    public void GetEntryDetailsTabs_IsolatesInvalidPluginDefinedMetadata()
    {
        var capability = new FakeFeatureCapability(tabs:
        [
            new BrokenPropertiesTab(),
            Tab(string.Empty, 0),
            Tab("valid", 1)
        ]);
        var manager = new CatalogFeatureExtensionManager([capability]);

        Assert.Equal("valid", Assert.Single(manager.GetEntryDetailsTabs(Entry())).Key);
    }

    private sealed class BrokenPropertiesTab : ICatalogItemPropertiesTab
    {
        public string Key => throw new InvalidOperationException("broken metadata");
        public string Title => "Broken";
        public ICatalogItemPropertiesTabInstance CreateTab() => new TestEntryDetailsTab(() => new object());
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

    private static ICatalogItemPropertiesTab Tab(string key, int order) =>
        new TestPropertiesTab(key, key.ToUpperInvariant(), order, () => new TestEntryDetailsTab(() => new object()));

    private sealed class ItemNameDecoration(bool throwOnSupport = false) : ICatalogItemDecoration
    {
        public bool IsSupported(CatalogItem entry)
        {
            if (throwOnSupport)
            {
                throw new InvalidOperationException("boom");
            }

            Tooltip = entry.Id;
            return entry.Id != "unsupported";
        }

        public string? BadgeText => "Badge";
        public string? BadgeIcon => null;
        public string? Tooltip { get; private set; }
        public bool Attention => false;
    }

    private sealed class TestDecoration(string id, string badgeText, bool attention) : ICatalogItemDecoration
    {
        public bool IsSupported(CatalogItem entry) => entry.Id == id;
        public string? BadgeText => badgeText;
        public string? BadgeIcon => null;
        public string? Tooltip => id;
        public bool Attention => attention;
    }

    private sealed record TestColumn(string Key, string Title, int Order) : IDetailsColumn
    {
        public IReadOnlyCollection<CatalogComparisonMethod> SupportedExpressions => [];
        public string? GetValue(CatalogItem item) => null;
        public System.Linq.Expressions.Expression<Func<CatalogItem, bool>> BuildFilter(CatalogComparisonMethod comparisonMethod, string searchTerm) =>
            throw new UnsupportedCatalogComparisonException(comparisonMethod);
    }

    private sealed class FakeFeatureCapability(
        IReadOnlyCollection<ICatalogItemDecoration>? decorations = null,
        IReadOnlyList<IDetailsColumn>? columns = null,
        IReadOnlyList<MenuContribution>? commands = null,
        IReadOnlyList<ICatalogItemPropertiesTab>? tabs = null,
        bool columnsError = false,
        IReadOnlyList<ToolbarContribution>? toolbars = null) : ICatalogFeaturePluginCapability, IMenuPluginCapability
    {
        public event EventHandler? DataChanged;

        public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

        public IReadOnlyCollection<ICatalogItemDecoration> CatalogItemDecorations =>
            decorations ?? [];

        public IReadOnlyList<IDetailsColumn> DetailsColumns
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


        public IReadOnlyCollection<MenuContribution> ContextMenuContributions => commands ?? [];
        public IReadOnlyCollection<MenuContribution> MenuContributions => [];
        public IReadOnlyList<ToolbarContribution> Toolbars => toolbars ?? [];

        public IReadOnlyList<ICatalogItemPropertiesTab> GetEntryDetailsTabs(CatalogItem entry) => tabs ?? [];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void RaiseDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

        public void RaiseDetailsTabRequested(EntryDetailsTabRequestEventArgs args) =>
            DetailsTabRequested?.Invoke(this, args);
    }
}
