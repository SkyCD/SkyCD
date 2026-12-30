using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;

namespace SkyCD.App.PluginHost;

/// <summary>Keeps plugin writes bound to the catalog and formats captured during assessment.</summary>
public sealed class CatalogSaveHostApi(
    RepositoryManager repositories,
    OpenCatalogState openCatalog,
    Func<FileFormatManager> formats)
{
    private readonly ConditionalWeakTable<ICatalog, ConcurrentDictionary<string, ExportContext>> writePlans = new();
    private FileFormatManager? fileFormats;

    public IFileFormatService FileFormats => LazyInitializer.EnsureInitialized(ref fileFormats, () =>
        new FileFormatManager(formats, () => openCatalog.Path, AssessDataLossAsync, WriteCatalogAsync));

    private Task<FileFormatDataLossCollection> AssessDataLossAsync(string formatId, string fileName,
        ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var context = CaptureWrite(formatId, catalog);
        writePlans.GetValue(catalog, _ => new(StringComparer.OrdinalIgnoreCase))[formatId] = context;
        return context.Plan.AssessAsync(context.Formats, fileName, cancellationToken);
    }

    private async Task<long> WriteCatalogAsync(string formatId, ICatalog catalog, string destinationPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var context = writePlans.TryGetValue(catalog, out var plans) && plans.TryRemove(formatId, out var assessed)
            ? assessed
            : CaptureWrite(formatId, catalog);
        return await context.Formats.WriteNewCatalogFileAsync(context.Plan.FormatId, destinationPath, context.Plan.Output,
            context.Password, context.Plan.VerifySource, cancellationToken).ConfigureAwait(false);
    }

    private ExportContext CaptureWrite(string formatId, ICatalog catalog)
    {
        var manager = formats();
        var defaultPassword = CatalogPropertyProtection.DefaultPassword;
        if (catalog is not IWorkingCatalogRepository working)
            return new ExportContext(manager, new CatalogWritePlan(formatId, catalog, catalog, new()), defaultPassword);

        var password = CatalogPropertyProtection.CatalogPassword ?? defaultPassword;
        var source = new CatalogWriteSource(working.State, working.Repositories ?? repositories,
            manager.SecretPropertyNames, working);
        return new ExportContext(manager, source.Prepare(formatId, preserveSourceFormat: true), password);
    }

    private sealed record ExportContext(FileFormatManager Formats, CatalogWritePlan Plan, string? Password);
}
