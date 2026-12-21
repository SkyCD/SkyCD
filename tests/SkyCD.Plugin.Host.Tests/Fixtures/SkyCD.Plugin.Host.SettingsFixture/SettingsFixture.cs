using System;
using System.Collections.Generic;
using SkyCD.SDK.Database.PluginData;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Localization;
using SkyCD.SDK.UI;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Collections;

[assembly: PluginId(SkyCD.Plugin.Host.SettingsFixture.FixtureConfigurationCapability.Id)]

namespace SkyCD.Plugin.Host.SettingsFixture;

public sealed class FixtureSettings : IModel<string>
{
    public string Id => "settings";
    public string? Greeting { get; set; }
    public string? Signature { get; set; }
}

public sealed class FixtureConfigurationCapability : IPluginConfigurationCapability, IMenuPluginCapability, IPluginConfigurationPage
{
    public const string Id = "fixture.configuration";
    public const string PageId = "fixture.configuration.general";
    public const string Title = "Fixture Configuration";
    public const string Greeting = "greeting";
    public const string Signature = "signature";
    public const string DefaultGreeting = "Fixture greeting";
    public const string DefaultSignature = "Fixture signature";

    public const string CommandId = "fixture.configuration.open";
    public const string CommandTitleKey = "menu.configuration.open";
    public const string TranslationDomain = "plugins.host.settingsfixture";

    private readonly IUserInterfaceService? userConfiguration;
    private readonly ITranslationService? translations;
    private readonly IPluginSettingsCollection<FixtureSettings, string>? settings;

    public FixtureConfigurationCapability(IUserInterfaceService? userConfiguration = null,
        ITranslationService? translations = null, IPluginDatabaseService? storage = null)
    {
        this.userConfiguration = userConfiguration;
        this.translations = translations;
        settings = storage?.GetSettingsCollection<FixtureSettings, string>();
        translations?.RegisterCatalog(new EmbeddedTranslationCatalog(GetType().Assembly,
            "SkyCD.Plugin.Host.SettingsFixture.Translations."));
    }

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
        [new OpenMenuItem(this, translations?.Get(CommandTitleKey) ?? CommandTitleKey)];

    private sealed class OpenMenuItem(FixtureConfigurationCapability owner, string title) : IPositionedMenuItem
    {
        public string CommandId => FixtureConfigurationCapability.CommandId;
        public string Title => title;
        public string Location => "Tools";
        public Task ExecuteAsync(SkyCD.SDK.Database.Catalog.ICatalog activeCatalog, IReadOnlyCollection<SkyCD.SDK.Database.Catalog.Items.CatalogItem> selection, CancellationToken cancellationToken = default) => owner.OpenAsync(cancellationToken);
    }

    public IReadOnlyDictionary<string, IPluginConfigurationPage> ConfigurationPages =>
        new Dictionary<string, IPluginConfigurationPage> { [PageId] = this };

    string IPluginConfigurationPage.Title => Title;

    public Task OpenAsync(CancellationToken cancellationToken = default) =>
        userConfiguration?.AvailableConfigurationPages.TryGetValue($"plugin:{Id}/{PageId}", out var page) == true
            ? page.OpenAsync(cancellationToken) : Task.CompletedTask;

    public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IPluginConfigurationPageInstance>(new Instance(settings));

    private sealed class Instance(IPluginSettingsCollection<FixtureSettings, string>? storage) : IPluginConfigurationPageInstance
    {
        private readonly FixtureSettings initial = storage?.Get() ?? new FixtureSettings();
        private TextBox? input;
        private bool disposed;
        private bool committed;
        private string GreetingValue => input?.Text ?? initial.Greeting ?? DefaultGreeting;
        public bool IsChanged => !committed && input is not null && GreetingValue != (initial.Greeting ?? DefaultGreeting);
        public object Content => input ??= new TextBox { Text = initial.Greeting ?? DefaultGreeting };
        public Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return Task.FromResult(true);
        }
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var current = storage?.Get() ?? initial;
            current.Greeting = GreetingValue;
            current.Signature ??= initial.Signature ?? DefaultSignature;
            storage?.Save(current);
            committed = true;
            return Task.CompletedTask;
        }
        public void Dispose() => disposed = true;
    }
}
