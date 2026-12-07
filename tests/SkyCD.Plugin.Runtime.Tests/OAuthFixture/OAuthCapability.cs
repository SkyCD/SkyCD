using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Lifecycle;
using SkyCD.SDK.OAuth;

[assembly: PluginId("tests.runtime.oauth")]
[assembly: MinHostVersion("3.0.0")]

namespace Tests.PluginOAuth;

public sealed class OAuthCapability(IOAuthService oauth, IHostDialogService dialogs) : IPluginCapability
{
    public IOAuthService OAuth { get; } = oauth;
    public IHostDialogService Dialogs { get; } = dialogs;
}
