using NuGet.Versioning;
using SkyCD.App.DependencyInjection.Registrators;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.SDK.UI.Modal;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Plugin.Runtime.Discovery;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class ModalCapabilityRegistrationTests
{
    [Fact]
    public void RegisteredModalAppearsOnceWithBothKeyedAndUnkeyedServices()
    {
        using var services = new Container();
        var plugin = new DiscoveredPlugin
        {
            Id = "fixture.modal",
            Name = "Fixture Modal",
            Version = new Version(1, 0),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "fixture.modal.dll",
            Capabilities = [new FixtureModal()]
        };
        PluginServiceRegistrator.RegisterCapabilities(services, plugin);
        services.Register<ModalExtensionManager>();

        var keyed = services.Resolve<IModalPluginCapability>(serviceKey: typeof(IModalPluginCapability));
        Assert.IsType<FixtureModal>(keyed);
        var registration = Assert.Single(services.Resolve<ModalExtensionManager>().GetModalRegistrations());
        Assert.Equal("fixture.modal.open", registration.ModalId);
    }

    [Fact]
    public async Task OpenAsync_ReturnsConfirmedOutput_ForFixture()
    {
        var service = new ModalExtensionManager([new FixtureModal()]);

        var request = new ModalOpenRequest
        {
            ModalId = "fixture.modal.open",
            Input = new ModalPayload("fixture.modal.open.input", new Dictionary<string, object?>
            {
                ["count"] = 3
            }),
            GrantedPermissions = ["fixture.read", "fixture.write"]
        };

        var result = await service.OpenAsync(request, timeout: TimeSpan.FromSeconds(1));

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Output);
        Assert.Equal("fixture.modal.open.output", result.Output!.TypeId);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Output.Value);
        Assert.Equal("ready", payload["state"]);
    }

    [Fact]
    public async Task OpenAsync_ReturnsError_WhenRequiredPermissionMissing()
    {
        var service = new ModalExtensionManager([new FixtureModal()]);
        var request = new ModalOpenRequest
        {
            ModalId = "fixture.modal.open",
            Input = new ModalPayload("fixture.modal.open.input", null),
            GrantedPermissions = ["fixture.read"]
        };

        var result = await service.OpenAsync(request, timeout: TimeSpan.FromSeconds(1));

        Assert.False(result.Success);
        Assert.Contains("Missing required permissions", result.Error);
    }

    private sealed class FixtureModal : IModalPluginCapability
    {
        public ModalDescriptor Modal => new("fixture.modal.open", "Open fixture", Width: 320, Height: 200,
            RequiredPermissions: ["fixture.read", "fixture.write"],
            InputContract: new ModalPayloadContract("fixture.modal.open.input", IsRequired: true),
            OutputContract: new ModalPayloadContract("fixture.modal.open.output", IsRequired: true));

        public Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request,
            System.Threading.CancellationToken cancellationToken = default) =>
            Task.FromResult(new ModalOpenResult
            {
                Success = true,
                Output = new ModalPayload("fixture.modal.open.output",
                    new Dictionary<string, object?> { ["state"] = "ready" })
            });
    }
}
