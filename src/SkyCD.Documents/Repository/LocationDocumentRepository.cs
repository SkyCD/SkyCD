using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents.Exceptions;

namespace SkyCD.Documents.Repository;

public sealed class LocationDocumentRepository : RepositoryBase<LocationDocument>
{
    // LiteCore limits IDs to 240 UTF-8 bytes. Leave room for a hyphen and an Int32 suffix.
    private const int MaxLocationIdBaseBytes = 240 - 11;

    public IReadOnlyList<LocationDocument> GetOrdered()
    {
        return GetAll()
            .Where(static location => !string.IsNullOrWhiteSpace(location.Name))
            .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public LocationDocument? FindByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        return GetAll().FirstOrDefault(location =>
            string.Equals(location.Name?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public LocationDocument CreateLocation(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new LocationNameRequiredException();
        }

        var trimmed = name.Trim();
        if (FindByName(trimmed) is not null)
        {
            throw new LocationDuplicateNameException(trimmed);
        }

        var location = new LocationDocument { Id = BuildLocationId(trimmed, GetAll()), Name = trimmed };
        Save(location.Id, location);
        return location;
    }

    public LocationDocument GetOrCreateFromPreset(LocationDocument preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var name = preset.Name.Trim();
        if (name.Length == 0)
        {
            throw new LocationNameRequiredException();
        }

        return DatabaseGate.Run(Collection.Database, () =>
        {
            if (FindByName(name) is { } existing)
            {
                return existing;
            }

            var location = new LocationDocument
            {
                Id = BuildLocationId(name, GetAll()),
                Name = name,
                IsGeographic = preset.IsGeographic,
                Address = preset.Address,
                CountryCode = preset.CountryCode,
                City = preset.City,
                Floor = preset.Floor,
                Unit = preset.Unit,
                Latitude = preset.Latitude,
                Longitude = preset.Longitude
            };
            Save(location.Id, location);
            return location;
        });
    }

    internal static string BuildLocationId(string name, IEnumerable<LocationDocument> existing)
    {
        var normalizedName = name.Trim().ToLowerInvariant();
        var slug = new StringBuilder("loc-");
        foreach (var character in normalizedName)
        {
            if (char.IsLetterOrDigit(character))
            {
                slug.Append(character);
            }
            else if (slug.Length > 4 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var candidate = slug.ToString().TrimEnd('-');
        if (candidate.Length <= 4)
        {
            candidate = "loc-unassigned";
        }

        if (Encoding.UTF8.GetByteCount(candidate) > MaxLocationIdBaseBytes)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedName));
            candidate = "loc-" + Convert.ToHexStringLower(hash);
        }

        var taken = new HashSet<string>(
            existing.Select(static location => location.Id),
            StringComparer.Ordinal);
        if (!taken.Contains(candidate))
        {
            return candidate;
        }

        var suffix = 2;
        while (taken.Contains($"{candidate}-{suffix}"))
        {
            suffix++;
        }

        return $"{candidate}-{suffix}";
    }
}
