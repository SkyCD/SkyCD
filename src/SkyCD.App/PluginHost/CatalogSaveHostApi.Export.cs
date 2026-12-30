using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Catalog;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;

using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.FileFormats;

using FsDirectory = SkyCD.IO.FileSystem.Directory;

namespace SkyCD.App.PluginHost;

public sealed partial class CatalogSaveHostApi
{
    private readonly ConditionalWeakTable<ICatalog, Dictionary<string, ExportContext>> exportContexts = new();
    private readonly object contextGate = new();
    private FileFormatManager? fileFormats;

    public IFileFormatService FileFormats => LazyInitializer.EnsureInitialized(ref fileFormats, () =>
        new FileFormatManager(formats, () => openCatalog.Path, AssessDataLossAsync, WriteCatalogPartAsync));

    private Task<FileFormatDataLossCollection> AssessDataLossAsync(string formatId, string fileName,
        ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var context = CreateContext(catalog);
        lock (contextGate)
        {
            var plans = exportContexts.GetValue(catalog, _ => new(StringComparer.OrdinalIgnoreCase));
            plans[formatId] = context;
        }

        return context.Formats.AssessDataLossAsync(formatId, fileName, context.Assessment, context.Loss,
            cancellationToken, requireSuccessfulAssessment: true);
    }

    private async Task<long> WriteCatalogPartAsync(string formatId, string fileName, ICatalog catalog,
        string destinationPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExportContext? assessed = null;
        lock (contextGate)
        {
            if (exportContexts.TryGetValue(catalog, out var plans))
            {
                plans.Remove(formatId, out assessed);
            }
        }

        var context = assessed ?? CreateContext(catalog);
        context.Verify?.Invoke();
        var path = Path.GetFullPath(destinationPath);
        var destinationDirectory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(destinationDirectory);
        using var staging = FsDirectory.CreateTempDirectory(".skycd-part-", destinationDirectory);
        var stagePath = Path.Combine(staging.Path, Path.GetFileName(fileName));
        var length = await context.Formats.WriteCatalogPartAsync(formatId, stagePath, context.Output,
            context.Password, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        context.Verify?.Invoke();
        File.Move(stagePath, path, overwrite: false);
        return length;
    }

    private ExportContext CreateContext(ICatalog repository)
    {
        var formatManager = formats();
        var password = CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword;
        if (repository is not IWorkingCatalogRepository working)
            return new ExportContext(formatManager, repository, repository, new FileFormatDataLossCollection(), null,
                CatalogPropertyProtection.DefaultPassword);

        working.VerifyAccess();
        var source = new CatalogWriteSource(working.State, working.Repositories ?? repositories,
            GetCatalogSecretPropertyNames(pluginManager()), working);
        return new ExportContext(formatManager, source.Assessment, source.Output, source.AssessmentLoss,
            source.VerifyCurrent, password);
    }

    internal static IReadOnlySet<string> GetCatalogSecretPropertyNames(PluginManager manager) =>
        manager.Plugins.SelectMany(plugin => plugin.Capabilities).OfType<IHasSecretProperties>()
            .SelectMany(plugin => plugin.SecretPropertiesNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private sealed record ExportContext(FileFormatManager Formats, ICatalog Assessment,
        ICatalog Output, FileFormatDataLossCollection Loss,
        Action? Verify, string? Password);
}
