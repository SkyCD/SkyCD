using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Presentation.Catalog;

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

            Stream? source = null;
            if (File.Exists(path) || !Directory.Exists(path))
            {
                source = File.OpenRead(path);
            }

            await using (source)
            {
                var stream = source ?? Stream.Null;
                var formatId = string.IsNullOrWhiteSpace(selectedFormatId)
                    ? formats.GetReaderFor(path, source).SupportedFormat.FormatId
                    : formats.ResolveFormatId(selectedFormatId, path, forWrite: false);
                if (source is not null && source.CanSeek)
                {
                    source.Position = 0;
                }

                var result = await formats.ReadAsync(new FileFormatReadRequest
                {
                    FormatId = formatId,
                    Source = stream,
                    FileName = Path.GetFileName(path),
                    SourcePath = path,
                    Progress = readProgress
                }, cancellationToken);
                readProgress.Report(100);
                cancellationToken.ThrowIfCancellationRequested();
                var importProgress = new StageProgress(progress, 50, 100);
                var catalog = import(result.Payload, formatId, importProgress);
                importProgress.Report(100);
                return catalog;
            }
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
