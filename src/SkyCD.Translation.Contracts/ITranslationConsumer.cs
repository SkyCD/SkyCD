using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Translation.Contracts;

/// <summary>Receives the translation provider after the host activates both plugins.</summary>
/// <remarks>
/// Implement this on a plugin capability. The provider link is the package reference to the translation
/// provider's contracts, and <see cref="ITranslator.ProviderId"/> names the plugin that serves it.
/// </remarks>
public interface ITranslationConsumer : IRequiredPluginConsumer
{
    void InitializeTranslation(ITranslator translator);

    string IRequiredPluginConsumer.ProviderId => ITranslator.ProviderId;

    void IRequiredPluginConsumer.InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        if (provider?.GetService<ITranslator>() is { } translator)
        {
            InitializeTranslation(translator);
        }
    }
}
