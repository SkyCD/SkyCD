using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.OAuth;

[assembly: PluginId("tests.runtime.oauth")]
[assembly: MinHostVersion("3.0.0")]

namespace Tests.PluginOAuth;

public sealed class OAuthCapability(IOAuthService oauth) : IPluginCapability
{
    public IOAuthService OAuth { get; } = oauth;
}
