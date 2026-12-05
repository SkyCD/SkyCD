using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.SDK.Capabilities.Modal;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Sample.Modal;
using Xunit;

namespace SkyCD.Plugin.Host.Tests.Samples;

[Trait("HostPlugin", "SkyCD.Plugin.Sample.Modal")]
public class SampleModalPluginTests
{
    [Fact]
    public void RegisteredSampleModalAppearsOnceWithBothKeyedAndUnkeyedServices()
    {
        using var services = new Container();
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(SampleModalPlugin).Assembly);
        plugin.RegisterPluginServices(services);
        services.Register<ModalExtensionManager>();

        var keyed = services.Resolve<IModalPluginCapability>(serviceKey: typeof(IModalPluginCapability));
        Assert.IsType<SampleModalPlugin>(keyed);
        var registration = Assert.Single(services.Resolve<ModalExtensionManager>().GetModalRegistrations());
        Assert.Equal("sample.modal.confirm-export", registration.ModalId);
    }

    [Fact]
    public async Task OpenAsync_ReturnsConfirmedOutput_ForSampleModal()
    {
        var service = new ModalExtensionManager([new SampleModalPlugin()]);

        var request = new ModalOpenRequest
        {
            ModalId = "sample.modal.confirm-export",
            Input = new ModalPayload("sample.modal.confirm-export.input", new Dictionary<string, object?>
            {
                ["selectedCount"] = 3
            }),
            GrantedPermissions = ["catalog.read", "catalog.export"]
        };

        var result = await service.OpenAsync(request, timeout: TimeSpan.FromSeconds(1));

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Output);
        Assert.Equal("sample.modal.confirm-export.output", result.Output!.TypeId);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Output.Value);
        Assert.Equal("True", payload["confirmed"]?.ToString());
        Assert.NotNull(payload["timestampUtc"]);
    }

    [Fact]
    public async Task OpenAsync_ReturnsError_WhenRequiredPermissionMissing()
    {
        var service = new ModalExtensionManager([new SampleModalPlugin()]);
        var request = new ModalOpenRequest
        {
            ModalId = "sample.modal.confirm-export",
            Input = new ModalPayload("sample.modal.confirm-export.input", null),
            GrantedPermissions = ["catalog.read"]
        };

        var result = await service.OpenAsync(request, timeout: TimeSpan.FromSeconds(1));

        Assert.False(result.Success);
        Assert.Contains("Missing required permissions", result.Error);
    }
}
