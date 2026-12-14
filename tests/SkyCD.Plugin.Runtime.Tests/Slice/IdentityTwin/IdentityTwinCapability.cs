using System.Reflection;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Attributes;

[assembly: AssemblyVersion("2.5.0.0")]
[assembly: PluginId("tests.runtime.identity-twin")]

namespace Tests.PluginIdentityTwin;

public sealed class IdentityTwinCapability : IPluginCapability;
