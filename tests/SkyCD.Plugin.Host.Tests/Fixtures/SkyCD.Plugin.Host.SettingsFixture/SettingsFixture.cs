using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Attributes;

[assembly: PluginId(SkyCD.Plugin.Host.SettingsFixture.FixtureConfigurationCapability.Id)]

namespace SkyCD.Plugin.Host.SettingsFixture;

public sealed class FixtureConfigurationCapability : IPluginConfigurationCapability
{
    public const string Id = "fixture.configuration";
    public const string PageId = "fixture.configuration.general";
    public const string Title = "Fixture Configuration";
    public const string Greeting = "greeting";
    public const string Signature = "signature";
    public const string DefaultGreeting = "Fixture greeting";
    public const string DefaultSignature = "Fixture signature";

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
