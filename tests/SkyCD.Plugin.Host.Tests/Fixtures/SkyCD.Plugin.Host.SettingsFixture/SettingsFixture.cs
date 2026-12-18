using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

[assembly: PluginId(SkyCD.Plugin.Host.SettingsFixture.FixtureConfigurationCapability.Id)]

namespace SkyCD.Plugin.Host.SettingsFixture;

public sealed class FixtureSettings : IModel
{
    public string? Greeting { get; set; }
    public string? Signature { get; set; }
}

public sealed class FixtureConfigurationCapability : IPluginConfigurationCapability<FixtureSettings>, IMenuPluginCapability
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

    private readonly IUserConfigurationService? userConfiguration;
    private readonly ITranslationService? translations;

    public FixtureConfigurationCapability(IUserConfigurationService? userConfiguration = null,
        ITranslationService? translations = null)
    {
        this.userConfiguration = userConfiguration;
        this.translations = translations;
        translations?.RegisterCatalog(new EmbeddedTranslationCatalog(GetType().Assembly,
            "SkyCD.Plugin.Host.SettingsFixture.Translations."));
    }

    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
        [new(CommandId, translations?.Get(CommandTitleKey) ?? CommandTitleKey, "Tools")];

    public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default) =>
        userConfiguration?.OpenPageAsync(PageId, cancellationToken) ?? Task.CompletedTask;

    public IReadOnlyList<PluginConfigurationDescriptor> Configurations => [new(PageId, Title)];

    public Task<PluginConfigurationPage<FixtureSettings>> CreatePageAsync(
        PluginConfigurationRequest<FixtureSettings> request,
        CancellationToken cancellationToken = default)
    {
        TextBox? input = null;
        var greeting = request.CurrentSettings.Greeting ?? DefaultGreeting;
        var signature = request.CurrentSettings.Signature ?? DefaultSignature;
        return Task.FromResult(new PluginConfigurationPage<FixtureSettings>(
            () => input = new TextBox { Text = greeting },
            _ => Task.FromResult(new PluginConfigurationResult<FixtureSettings>
            {
                Success = true,
                Settings = new FixtureSettings
                {
                    Greeting = input?.Text ?? greeting,
                    Signature = signature
                }
            })));
    }
}
