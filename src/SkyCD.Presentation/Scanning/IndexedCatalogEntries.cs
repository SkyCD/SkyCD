using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;

namespace SkyCD.Presentation.Scanning;

internal static class IndexedCatalogEntries
{
    public static IReadOnlyList<CatalogDocument> AddToScan(
        IReadOnlyList<CatalogDocument> scan,
        IReadOnlyList<CatalogDocument> prepared,
        IReadOnlyDictionary<string, IReadOnlyList<IndexedCatalogMember>> itemsByEntry,
        CancellationToken cancellationToken)
    {
        if (itemsByEntry.Count == 0)
        {
            return scan;
        }

        var enriched = new List<CatalogDocument>(scan.Count);
        for (var index = 0; index < scan.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = scan[index];
            if (!itemsByEntry.TryGetValue(prepared[index].Id, out var items))
            {
                enriched.Add(source);
                continue;
            }

            var root = new Member(source.Id, source.Name, source.ParentId);
            var members = new List<Member>();
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddMember(root, item, members);
            }

            // Parents are created first, so a reverse pass can sum each virtual folder's contents.
            foreach (var member in Enumerable.Reverse(members))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (member.Children.Count > 0)
                {
                    member.Size = member.Children.Values.Sum(child => child.Size);
                    member.ModifiedUtc = null;
                }
            }

            enriched.Add(root.Children.Count == 0
                ? source
                : source.WithSize(source.Size, source.HasKnownSize, root.Children.Count));
            enriched.AddRange(members.Select(member => member.ToDocument()));
        }

        return enriched;
    }

    private static void AddMember(Member root, IndexedCatalogMember item, List<Member> members)
    {
        var path = item.Name.Replace('\\', '/');
        if (path.StartsWith('/') || (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0])))
        {
            return;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => segment != ".").ToArray();
        if (segments.Length == 0 || segments.Any(segment => segment == ".." || segment.Contains('\0')))
        {
            return;
        }

        var parent = root;
        foreach (var segment in segments)
        {
            if (!parent.Children.TryGetValue(segment, out var child))
            {
                child = new Member($"member-{Guid.NewGuid():N}", segment, parent.Id);
                parent.Children.Add(segment, child);
                members.Add(child);
            }

            parent = child;
        }

        if (!parent.IsListed)
        {
            parent.IsListed = true;
            parent.IsDirectory = path.EndsWith('/');
            parent.Size = parent.IsDirectory ? 0 : item.SizeBytes;
            parent.ModifiedUtc = item.ModifiedUtc;
            parent.CatalogProperties = item.CatalogProperties;
        }
    }

    private sealed class Member(string id, string name, string? parentId)
    {
        public string Id { get; } = id;
        public Dictionary<string, Member> Children { get; } = new(StringComparer.Ordinal);
        public bool IsListed { get; set; }
        public bool IsDirectory { get; set; }
        public long Size { get; set; }
        public DateTimeOffset? ModifiedUtc { get; set; }
        public IReadOnlyDictionary<string, object?> CatalogProperties { get; set; } =
            ReadOnlyDictionary<string, object?>.Empty;

        public CatalogDocument ToDocument()
        {
            var properties = new PropertiesCollection();
            foreach (var (key, value) in CatalogProperties)
            {
                properties[key] = value;
            }
            if (ModifiedUtc is { } modified)
            {
                properties[KnownPropertyKeys.LastWriteTime] = modified.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }

            return new CatalogDocument
            {
                Id = Id,
                ParentId = parentId,
                Name = name,
                Type = IsDirectory || Children.Count > 0 ? CatalogDocumentType.Folder : CatalogDocumentType.File,
                Size = Size,
                ChildrenCount = Children.Count,
                Properties = properties
            };
        }
    }
}
