using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;

[assembly: PluginId(SkyCD.Plugin.Host.SettingsFixture.FixtureConfigurationCapability.Id)]

namespace SkyCD.Plugin.Host.SettingsFixture;

public sealed class FixtureConfigurationCapability : IPluginConfigurationCapability, IMenuPluginCapability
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

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        TextBox? input = null;
        var greeting = request.CurrentSettings.GetValueOrDefault(Greeting) ?? DefaultGreeting;
        var signature = request.CurrentSettings.GetValueOrDefault(Signature) ?? DefaultSignature;
        return Task.FromResult(new PluginConfigurationPage(
            () => input = new TextBox { Text = greeting },
            _ => Task.FromResult(new PluginConfigurationResult
            {
                Success = true,
                Settings = new Dictionary<string, string?>
                {
                    [Greeting] = input?.Text ?? greeting,
                    [Signature] = signature
                }
            })));
    }
}
