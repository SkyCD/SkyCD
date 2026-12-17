using System;
using System.Collections.Generic;
using System.IO;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AppOptionsMigrationTests
{
    [Fact]
    public void OldProfile_MigratesLegacyOptionsOnceAndRemovesLegacyKeys()
    {
        using var fixture = new Fixture();
        fixture.SaveLegacy(new LegacyOptionsDocument
        {
            IncludeMetadata = true,
            OptionsTabIndex = 12,
            IsMcpServerEnabled = false,
            McpPort = 8787,
            IsMcpStatusIconVisible = false,
            ExposedMcpTools = ["skycd.open", "skycd.plugins.list"]
        }, includeExtendedInfo: false);

        var options = fixture.Options.GetOrCreateAppOptions();
        AppOptionsMigration.MigrateAppOptions(fixture.Options, options, fixture.Settings);

        Assert.False(options.IncludeMetadata);
        Assert.Equal(["file"], options.VisibleToolbarIds);
        Assert.Equal(OptionsPluginPage.GetCategoryId("skycd.mcp", "tools"), options.OptionsCategoryId);
        var settings = fixture.Settings.GetSettings("skycd.mcp");
        Assert.Equal("False", settings["enabled"]);
        Assert.Equal("False", settings["show_status_icon"]);
        Assert.Equal("8787", settings["port"]);
        Assert.Equal("[\"skycd.open\",\"skycd.plugins.list\"]", settings["exposed_tools"]);

        using var stored = fixture.Options.Collection.GetDocument(AppOptionsDocument.DocumentId);
        Assert.NotNull(stored);
        Assert.False(stored!.Contains("IncludeExtendedInfo"));
        Assert.False(stored.Contains("OptionsTabIndex"));
        Assert.False(stored.Contains("HasMigratedMcpOptions"));
        Assert.False(stored.Contains("IsMcpServerEnabled"));
        Assert.False(stored.Contains("McpPort"));
        Assert.False(stored.Contains("IsMcpStatusIconVisible"));
        Assert.False(stored.Contains("ExposedMcpTools"));
        Assert.Equal(OptionsPluginPage.GetCategoryId("skycd.mcp", "tools"),
            stored.GetString("OptionsCategoryId"));

        fixture.Settings.SaveSettings("skycd.mcp", new Dictionary<string, string?> { ["port"] = "9999" });
        var reloaded = fixture.Options.GetOrCreateAppOptions();
        AppOptionsMigration.MigrateAppOptions(fixture.Options, reloaded, fixture.Settings);

        Assert.Equal("9999", fixture.Settings.GetSettings("skycd.mcp")["port"]);
        Assert.False(reloaded.IncludeMetadata);
        Assert.Equal(["file"], reloaded.VisibleToolbarIds);
    }

    [Fact]
    public void AlreadyMigratedFlag_PreservesPluginSettingsAndStripsLegacyKeys()
    {
        using var fixture = new Fixture();
        fixture.Settings.SaveSettings("skycd.mcp", new Dictionary<string, string?> { ["port"] = "9999" });
        fixture.SaveLegacy(new LegacyOptionsDocument
        {
            HasMigratedMcpOptions = true,
            OptionsTabIndex = 2,
            ActiveToolbarId = "test.toolbar",
            IsMcpServerEnabled = false,
            McpPort = 8787,
            ExposedMcpTools = ["skycd.open"]
        }, includeExtendedInfo: true);

        var options = fixture.Options.GetOrCreateAppOptions();
        AppOptionsMigration.MigrateAppOptions(fixture.Options, options, fixture.Settings);

        Assert.True(options.IncludeMetadata);
        Assert.Equal(["test.toolbar"], options.VisibleToolbarIds);
        Assert.Equal(OptionsPluginPage.GetCategoryId("skycd.mcp", "server"), options.OptionsCategoryId);
        Assert.Equal("9999", fixture.Settings.GetSettings("skycd.mcp")["port"]);
        using var stored = fixture.Options.Collection.GetDocument(AppOptionsDocument.DocumentId);
        Assert.False(stored!.Contains("HasMigratedMcpOptions"));
        Assert.False(stored.Contains("McpPort"));
    }

    [Fact]
    public void LegacyMcpCategoryAlias_MapsToStablePluginCategoryId()
    {
        using var fixture = new Fixture();
        fixture.SaveLegacy(new LegacyOptionsDocument
        {
            OptionsCategoryId = "mcp-tools"
        }, includeExtendedInfo: null);

        var options = fixture.Options.GetOrCreateAppOptions();
        AppOptionsMigration.MigrateAppOptions(fixture.Options, options, fixture.Settings);

        Assert.Equal(OptionsPluginPage.GetCategoryId("skycd.mcp", "tools"), options.OptionsCategoryId);
        using var stored = fixture.Options.Collection.GetDocument(AppOptionsDocument.DocumentId);
        Assert.Equal(OptionsPluginPage.GetCategoryId("skycd.mcp", "tools"),
            stored!.GetString("OptionsCategoryId"));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TestWorkspace workspace = new();
        private readonly DatabaseManager database = new();

        public Fixture()
        {
            database.Connect("default", Path.Combine(workspace.Root, "db"));
            var repositories = new RepositoryManager(database);
            Options = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();
            Settings = new PluginConfigurationStore(
                (IRepository<PluginConfigurationDocument>)repositories.For<PluginConfigurationDocument>());
        }

        public AppOptionsDocumentRepository Options { get; }

        public PluginConfigurationStore Settings { get; }

        public void SaveLegacy(LegacyOptionsDocument legacy, bool? includeExtendedInfo)
        {
            using var raw = legacy.ToMutableDocument(AppOptionsDocument.DocumentId);
            if (includeExtendedInfo is { } value)
            {
                raw.SetBoolean("IncludeExtendedInfo", value);
            }

            Options.Collection.Save(raw);
        }

        public void Dispose()
        {
            database.Dispose();
            workspace.Dispose();
        }
    }

    private sealed class LegacyOptionsDocument
    {
        public bool IncludeMetadata { get; set; } = true;
        public string? ActiveToolbarId { get; set; }
        public int OptionsTabIndex { get; set; }
        public string? OptionsCategoryId { get; set; }
        public bool HasMigratedMcpOptions { get; set; }
        public bool IsMcpServerEnabled { get; set; } = true;
        public int McpPort { get; set; } = 8765;
        public bool IsMcpStatusIconVisible { get; set; } = true;
        public List<string>? ExposedMcpTools { get; set; }
    }
}
