using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Accounts;

namespace SkyCD.Presentation.Scanning;

public sealed record InternetSourceFile(
    string Name, long Size, CatalogDocument Source, string Address)
{
    public bool CanDrop => InternetSourceRefreshSettings.IsEnabled(Source);

    internal static InternetSourceFile? Resolve(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.Type != CatalogDocumentType.File)
        {
            return null;
        }

        return ResolveMagixAsset(file, find);
    }

    private static InternetSourceFile? ResolveMagixAsset(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.ParentId is not { } parentId || find(parentId) is not { } source ||
            !InternetSourceRefreshSettings.IsAccount(source) ||
            !Equals(source.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix") ||
            !Equals(file.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix") ||
            !Equals(file.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey),
                source.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey)) ||
            file.Properties.GetValueOrDefault("URL") is not string address || GetMagixDownloadUri(address) is null)
        {
            return null;
        }

        return new InternetSourceFile(file.Name, file.Size, source, address);
    }

    public static Uri? GetMagixDownloadUri(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        System.IO.Path.GetExtension(uri.AbsolutePath).Length > 0
            ? uri
            : null;
}
