using SkyCD.Core.Catalog;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Scanning;

public sealed record InternetSourceFile(
    string Name, long Size, CatalogDocument Source)
{
    internal string? LiveDocumentId { get; init; }

    internal string? LiveFolderType { get; init; }

    internal int? CatalogGeneration { get; init; }

    internal Func<Stream, CancellationToken, Task>? CopyLegacyFileAsync { get; init; }

    public bool CanDrop => LiveDocumentId is not null || InternetSourceRefreshSettings.IsEnabled(Source);

    internal static InternetSourceFile? Resolve(CatalogDocument file, Func<string, CatalogDocument?> find)
    {
        if (file.Type != CatalogDocumentType.File)
        {
            return null;
        }

        return ResolveLiveFile(file, find);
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
                return new InternetSourceFile(file.Name, file.Size, parent)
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
}
