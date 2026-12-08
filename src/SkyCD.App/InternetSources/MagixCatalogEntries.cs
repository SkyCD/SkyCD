using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App.InternetSources;

internal static class MagixCatalogEntries
{
    internal static bool HasLegacyConnection(CatalogDocument? folder) =>
        folder is not null && Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix") &&
        InternetSourceRefreshSettings.ReadEncryptedConnection(folder.Properties) is string { Length: > 0 } connection &&
        !CatalogPropertyProtection.IsEncrypted(connection);

    public static async Task<IReadOnlyList<CatalogDocument>> BuildAsync(AccountFolderPlan plan, string? parentId,
        IAccountCatalogSession session, PluginManager plugins, ScanTraversalOptions traversal, CancellationToken token)
    {
        return await CatalogPropertyProtection.RunForAccountAsync(session, async () =>
        {
            var products = await session.GetCatalogProductsAsync(plan.AccountKey, token);
            var connection = await session.ExportFolderConnectionAsync(plan.AccountKey, token);
            return BuildWithConnection(plan, parentId, plugins, traversal, products, connection, session);
        });
    }

    public static IReadOnlyList<CatalogDocument> BuildWithConnection(AccountFolderPlan plan, string? parentId,
        PluginManager plugins, ScanTraversalOptions traversal, IReadOnlyDictionary<string, AccountCatalogProduct> products,
        string? encryptedConnection, IAccountCatalogSession session)
    {
        var icon = plugins.AvailablePlugins.FirstOrDefault(plugin => plugin.Capabilities.Contains(session))
            ?.GetIconNearest(32);
        var documents = Build(plan, parentId, icon, products, traversal);
        if (encryptedConnection is not null)
        {
            documents[0].Properties[session.SecretPropertiesNames.Single()] = encryptedConnection;
        }

        return documents;
    }

    internal static IReadOnlyList<CatalogDocument> Build(AccountFolderPlan plan, string? parentId, byte[]? icon,
        IReadOnlyDictionary<string, AccountCatalogProduct> products, ScanTraversalOptions traversal)
    {
        var documents = AccountCatalogBuilder.BuildDocuments(plan, parentId);
        var root = documents[0];
        if (icon is { Length: > 0 })
        {
            root.Properties["Icon"] = $"data:image/png;base64,{Convert.ToBase64String(icon)}";
        }

        var result = new List<CatalogDocument> { root };
        foreach (var original in documents.Skip(1))
        {
            var recordId = (string)original.Properties["AccountRecordId"]!;
            var product = products.GetValueOrDefault(recordId);
            var assets = product?.Downloads ?? [];
            var installers = assets.Where(asset => asset.IsInstaller).ToArray();
            var entry = original.WithName(original.Name + ".exe");
            if (product?.SerialNumber is { } serial)
            {
                entry.Properties["Serial number"] = serial;
            }
            if (installers.FirstOrDefault() is { } primary)
            {
                entry.Properties["URL"] = primary.Url.AbsoluteUri;
            }

            if (Include(entry.Name, traversal))
            {
                result.Add(entry);
            }

            foreach (var asset in assets.Where(asset => !asset.IsInstaller).Concat(installers.Skip(1)))
            {
                var name = Path.GetFileName(Uri.UnescapeDataString(asset.Url.AbsolutePath));
                if (!Include(name, traversal))
                {
                    continue;
                }

                var assetId = $"{recordId}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(asset.Url.AbsoluteUri)))[..16]}";
                var properties = new PropertiesCollection(entry.Properties)
                {
                    ["AccountRecordId"] = assetId,
                    ["URL"] = asset.Url.AbsoluteUri
                };
                if (!asset.IsInstaller)
                {
                    properties.Remove("Serial number");
                }

                result.Add(new CatalogDocument
                {
                    Id = $"{entry.Id}-{assetId}",
                    ParentId = root.Id,
                    Name = name,
                    Type = CatalogDocumentType.File,
                    Properties = properties
                });
            }
        }

        return result;
    }

    private static bool Include(string name, ScanTraversalOptions traversal) =>
        !traversal.ExclusionPatterns.Any(pattern => !string.IsNullOrWhiteSpace(pattern) &&
            FileSystemName.MatchesSimpleExpression(pattern.Trim(), name, ignoreCase: true)) &&
        !ScanExclusionRule.IsExcludedByAny(traversal.ExclusionRules, name, isDirectory: false, ignoreCase: true) &&
        ScanExclusionRule.PassesInclusion(traversal.InclusionRules, name, isDirectory: false, ignoreCase: true);
}
