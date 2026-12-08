using System;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Core.Storage;

internal sealed class PluginProtectedProperties(string pluginId, Func<IPluginDataStorage> storage) : IEncryptedPropertyService
{
    private readonly ApplicationProtectedProperties applicationData = new(pluginId, storage);

    public IEncryptedPropertyService ApplicationData => applicationData;

    public bool IsPropertyEncrypted(object? value) => CatalogPropertyProtection.IsEncrypted(value);

    public object? Prepare(string propertyName, object? value) =>
        CatalogPropertyProtection.Properties.Prepare(propertyName, value);

    public object? Parse(string propertyName, object? value) =>
        CatalogPropertyProtection.Properties.Parse(propertyName, value);
}
