using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Core.Catalog.FileFormats;

public sealed class CatalogLoadService(FileFormatManager formats)
{
    public Task<T> LoadAsync<T>(string path, Func<object?, IProgress<int>, T> import,
        IProgress<int> progress, CancellationToken cancellationToken = default) =>
        LoadWithFormatAsync(path, (payload, _, stageProgress) => import(payload, stageProgress),
            progress, cancellationToken);

    internal Task<T> LoadWithFormatAsync<T>(string path, Func<object?, string, IProgress<int>, T> import,
        IProgress<int> progress, CancellationToken cancellationToken = default, string? selectedFormatId = null)
    {
        // Some legacy readers and database/tree operations are synchronous. Keep
        // the entire pipeline off the dispatcher, not just its file reads.
        return Task.Run(async () =>
        {
            var readProgress = new StageProgress(progress, 0, 50);
            readProgress.Report(0);

            var formatId = string.IsNullOrWhiteSpace(selectedFormatId)
                ? formats.GetReaderFor(path).SupportedFormat.FormatId
                : formats.ResolveFormatId(selectedFormatId, path, forWrite: false);
            using var fileCatalog = await formats.ReadCatalog(path, formatId, cancellationToken).ConfigureAwait(false);
            var payload = await CatalogFileImport.ReadAsync(fileCatalog, cancellationToken).ConfigureAwait(false);
            readProgress.Report(100);
            cancellationToken.ThrowIfCancellationRequested();
            var importProgress = new StageProgress(progress, 50, 100);
            var catalog = import(payload, formatId, importProgress);
            importProgress.Report(100);
            return catalog;
        }, cancellationToken);
    }

    private sealed class StageProgress(IProgress<int> target, int minimum, int maximum) : IProgress<int>
    {
        private int last = -1;
        private readonly object gate = new();

        public void Report(int value)
        {
            lock (gate)
            {
                var mapped = minimum + Math.Clamp(value, 0, 100) * (maximum - minimum) / 100;
                if (mapped <= last) return;
                last = mapped;
                target.Report(mapped);
            }
        }
    }
}
