using SkyCD.Core.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using SkyCD.Documents;
using SkyCD.App.StatusBar;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI.StatusBar;

namespace SkyCD.App.Media;

/// <summary>Downloads mime-db once and adds MIME types the current table does not already contain.</summary>
internal sealed class MimeCatalogUpdateTask(
    MimeTypeRegistry registry,
    IEnumerable<DiscoveredPlugin> plugins,
    Func<AppOptionsDocument> loadOptions,
    Action<AppOptionsDocument> saveOptions,
    OptionsDialogViewModel dialog,
    DesktopStatusBarService? statusBar,
    ILogger logger,
    Action completed) : IBackgroundTask
{
    public const string MimeDbUrl = "https://raw.githubusercontent.com/jshttp/mime-db/master/db.json";

    public int RescheduleInterval => 0;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        IStatusBarProgress? progress = null;
        try
        {
            progress = statusBar?.ShowProgress(100, LocalizationService.Current.Get(AppUiKeys.UpdateMimeTypesProgress));
            progress?.Report(1);
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
            using var response = await client.GetAsync(MimeDbUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var types = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            MimeTypeRegistry.ReadCatalog(stream, types);
            progress?.Report(70);
            MimeTypeRegistry.AddFormats(types, plugins.SelectMany(plugin => plugin.Capabilities));
            var missing = registry.Missing(types.ToDictionary(
                row => row.Key,
                row => (IReadOnlyCollection<string>)row.Value,
                StringComparer.Ordinal));
            progress?.Report(90);
            if (missing.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var stored = loadOptions();
                    stored.MimeTypeMappings ??= [];
                    var known = new HashSet<string>(stored.MimeTypeMappings.Select(row => row.MimeType), StringComparer.Ordinal);
                    foreach (var row in missing)
                    {
                        if (known.Add(row.MimeType))
                        {
                            stored.MimeTypeMappings.Add(row);
                        }
                    }

                    saveOptions(stored);
                    registry.SetOverrides(stored.MimeTypeMappings);
                    dialog.IncludeMimeTypes(missing);
                });
            }

            progress?.Report(100);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Updating the MIME type table from the internet failed.");
        }
        finally
        {
            progress?.Dispose();
            completed();
        }
    }
}
