using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Accounts;

namespace SkyCD.Presentation.Scanning;

public sealed record InternetSourceFile(
    string Name, long Size, CatalogDocument Source, string? Owner, string Address, string? Path)
{
    public bool CanDrop => InternetSourceRefreshSettings.IsEnabled(Source);

    internal static InternetSourceFile? Resolve(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.Type != CatalogDocumentType.File)
        {
            return null;
        }

        if (file.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey) is not string owner)
        {
            return ResolveMagixAsset(file, find);
        }

        // Catalogs saved before the file-path property was added may have extended properties
        // or only the imported entry names. Verify ancestry before using either representation.
        var parts = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { file.Id };
        var current = file;
        while (current.ParentId is { } parentId && visited.Add(parentId) && find(parentId) is { } parent)
        {
            if (!Equals(current.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey), owner))
            {
                return null;
            }

            var name = current.Properties.GetValueOrDefault(InternetSourceRefreshSettings.EntryNameKey) as string
                ?? current.Name;
            if (string.IsNullOrEmpty(name) || name is "." or ".." || name.Contains('/'))
            {
                return null;
            }

            parts.Push(name);
            if (InternetSourceRefreshSettings.ReadAddress(parent) is { } address)
            {
                if (!Equals(parent.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey), owner))
                {
                    return null;
                }

                var path = file.Properties.GetValueOrDefault(InternetSourceRefreshSettings.FilePathKey) as string
                    ?? file.Properties.GetValueOrDefault("FullName") as string
                    ?? string.Join('/', parts);
                return new InternetSourceFile(file.Name, file.Size, parent, owner, address, path);
            }

            current = parent;
        }

        return null;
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

        return new InternetSourceFile(file.Name, file.Size, source, null, address, null);
    }

    public static Uri? GetMagixDownloadUri(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        System.IO.Path.GetExtension(uri.AbsolutePath).Length > 0
            ? uri
            : null;
}
