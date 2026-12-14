using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Scanning;

public sealed record InternetSourceFile(
    string Name, long Size, CatalogDocument Source, string? Address)
{
    internal string? LiveDocumentId { get; init; }

    internal string? LiveFolderType { get; init; }

    internal int? CatalogGeneration { get; init; }

    public bool CanDrop => LiveDocumentId is not null || InternetSourceRefreshSettings.IsEnabled(Source);

    internal static InternetSourceFile? Resolve(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.Type != CatalogDocumentType.File)
        {
            return null;
        }

        return ResolveLiveFile(file, find) ?? ResolveMagixAsset(file, find);
    }

    private static InternetSourceFile? ResolveLiveFile(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceOwner) is not string owner)
        {
            return null;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { file.Id };
        var current = file;
        while (current.ParentId is { } parentId && visited.Add(parentId) &&
               find(parentId) is { Type: CatalogDocumentType.Folder } parent)
        {
            if (parent.Properties.GetValueOrDefault(CatalogRecordProjection.SourceTypeProperty) is string folderType)
            {
                return new InternetSourceFile(file.Name, file.Size, parent, Address: null)
                {
                    LiveDocumentId = file.Id,
                    LiveFolderType = folderType
                };
            }

            if (!Equals(parent.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceOwner), owner))
            {
                return null;
            }

            current = parent;
        }

        return null;
    }

    private static InternetSourceFile? ResolveMagixAsset(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.ParentId is not { } parentId || find(parentId) is not { } source ||
            !InternetSourceRefreshSettings.IsAccount(source) ||
            !Equals(source.Properties.GetValueOrDefault(InternetSourceRefreshSettings.LegacyAccountProviderKey), "magix") ||
            !Equals(file.Properties.GetValueOrDefault(InternetSourceRefreshSettings.LegacyAccountProviderKey), "magix") ||
            !Equals(file.Properties.GetValueOrDefault(InternetSourceRefreshSettings.LegacyAccountIdentifierKey),
                source.Properties.GetValueOrDefault(InternetSourceRefreshSettings.LegacyAccountIdentifierKey)) ||
            file.Properties.GetValueOrDefault("URL") is not string address || GetMagixDownloadUri(address) is null)
        {
            return null;
        }

        return new InternetSourceFile(file.Name, file.Size, source, address);
    }

    public static Uri? GetMagixDownloadUri(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        System.IO.Path.GetExtension(uri.AbsolutePath).Length > 0
            ? uri
            : null;
}
