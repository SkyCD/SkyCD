namespace SkyCD.Translation.Contracts;

/// <summary>Receives the translation provider after the host activates both plugins.</summary>
/// <remarks>
/// Implement this on a plugin capability and declare a required plugin dependency on
/// <see cref="ITranslator.ProviderId"/> in the consuming assembly.
/// </remarks>
public interface ITranslationConsumer
{
    void InitializeTranslation(ITranslator translator);
}
