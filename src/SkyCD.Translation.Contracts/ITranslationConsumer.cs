using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Translation.Contracts;

/// <summary>Receives the translation provider after the host activates both plugins.</summary>
/// <remarks>
/// Implement this on a plugin capability. The provider link is the package reference to the translation
/// provider's contracts, and <see cref="ITranslator.ProviderId"/> names the plugin that serves it.
/// </remarks>
public interface ITranslationConsumer : IRequiredPluginCapabilityConsumer
{
    void InitializeTranslation(ITranslator translator);

    string IRequiredPluginCapabilityConsumer.ProviderId => ITranslator.ProviderId;

    void IRequiredPluginCapabilityConsumer.InitializeRequiredProvider(IPluginCapabilityProvider? provider)
    {
        if (provider?.GetCapability<ITranslator>() is { } translator)
        {
            InitializeTranslation(translator);
        }
    }
}
