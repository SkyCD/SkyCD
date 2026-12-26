using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;

namespace SkyCD.Cli.Console.Plugins;

/// <summary>Shares the CLI package index across invocations of search, install and upgrade.</summary>
internal sealed class CliMarketplaceCatalog(
    string indexPath,
    string sourceKey,
    Func<CancellationToken, Task<PluginCatalogSnapshot>> fetch)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IgnoreReadOnlyProperties = true,
        Converters = { new PackageVersionConverter() }
    };

    public async Task<PluginCatalogSnapshot> LoadAsync(bool refresh, CancellationToken cancellationToken)
    {
        if (!refresh && await ReadAsync(cancellationToken) is { } cached)
        {
            return cached;
        }

        var snapshot = await fetch(cancellationToken);
        if (!snapshot.IsOffline && snapshot.FailingSources.Count == 0)
        {
            await PublishAsync(snapshot, cancellationToken);
        }

        return snapshot;
    }

    private async Task<PluginCatalogSnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var index = await JsonSerializer.DeserializeAsync<Index>(stream, JsonOptions, cancellationToken);
            return index?.SourceKey == sourceKey ? index.Snapshot : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // Recover from a missing or obsolete index by fetching the configured repositories.
            return null;
        }
    }

    private async Task PublishAsync(PluginCatalogSnapshot snapshot, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        var temporaryPath = $"{indexPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, new Index(sourceKey, snapshot), JsonOptions,
                    cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, indexPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private sealed record Index(string SourceKey, PluginCatalogSnapshot Snapshot);

    private sealed class PackageVersionConverter : JsonConverter<PluginPackageVersion>
    {
        public override PluginPackageVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String &&
                PluginPackageVersion.TryParse(reader.GetString(), out var version))
            {
                return version!;
            }

            throw new JsonException("Invalid package version in the Marketplace index.");
        }

        public override void Write(Utf8JsonWriter writer, PluginPackageVersion value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Original);
    }
}
