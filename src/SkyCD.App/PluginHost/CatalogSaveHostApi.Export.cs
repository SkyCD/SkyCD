using SkyCD.SDK.FileFormats.DataLoss;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog;
using SkyCD.Presentation.Catalog;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;

using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.FileFormats;

namespace SkyCD.App.PluginHost;

public sealed partial class CatalogSaveHostApi
{
    private readonly ConditionalWeakTable<ICatalog, ExportContext> exportContexts = new();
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
            exportContexts.Remove(catalog);
            exportContexts.Add(catalog, context);
        }

        return context.Formats.AssessDataLossAsync(formatId, fileName, context.Assessment, context.Loss,
            cancellationToken, requireSuccessfulAssessment: true);
    }

    private async Task<long> WriteCatalogPartAsync(string formatId, string fileName, ICatalog catalog,
        string destinationPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExportContext context;
        lock (contextGate)
        {
            context = exportContexts.GetValue(catalog, CreateContext);
            exportContexts.Remove(catalog);
        }

        var path = Path.GetFullPath(destinationPath);
        var stagingPath = Path.Combine(Path.GetDirectoryName(path)!, $".skycd-part-{Guid.NewGuid():N}");
        var staging = OperatingSystem.IsWindows() ? Directory.CreateDirectory(stagingPath) :
            Directory.CreateDirectory(stagingPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            context.Verify?.Invoke();
            var stagePath = Path.Combine(staging.FullName, Path.GetFileName(fileName));
            var length = await context.Formats.WriteCatalogPartAsync(formatId, stagePath, context.Output,
                context.Password, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            context.Verify?.Invoke();
            File.Move(stagePath, path, overwrite: false);
            return length;
        }
        finally
        {
            try { staging.Delete(recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private ExportContext CreateContext(ICatalog repository)
    {
        if (repository is not IWorkingCatalogRepository working)
            return new ExportContext(formats(), repository, repository, new FileFormatDataLossCollection(), null,
                CatalogPropertyProtection.DefaultPassword);

        working.VerifyAccess();
        var scope = CaptureScope(working.Repositories ?? repositories);
        var source = new CatalogWriteSource(working.State,
            GetCatalogSecretPropertyNames(pluginManager()), working);
        var scopeItems = new FileFormatDataLossCollection();
        scopeItems.AddRange(scope.Items);
        scopeItems.AddRange(source.TypedPropertyLoss);
        return new ExportContext(formats(), source.Assessment, source.Output, scopeItems,
            source.VerifyCurrent,
            CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword);
    }

    internal static IReadOnlySet<string> GetCatalogSecretPropertyNames(PluginManager manager) =>
        manager.Plugins.SelectMany(plugin => plugin.Capabilities).OfType<IHasSecretProperties>()
            .SelectMany(plugin => plugin.SecretPropertiesNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private sealed record ExportContext(FileFormatManager Formats, ICatalog Assessment,
        ICatalog Output, FileFormatDataLossCollection Loss,
        Action? Verify, string? Password);
}
