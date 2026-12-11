using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Services;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

/// <summary>Registers the plugin catalogs so notification assertions see real messages.</summary>
internal static class GenDescTestLocalization
{
    private static readonly object Gate = new();
    private static bool registered;

    public static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (registered) return;
            TranslationCatalogRegistration.Register(LocalizationService.Current, GenDescKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new GenDescPlugin(TestHostDialogService.Instance, registry: registry)));
            registered = true;
        }
    }

}

internal sealed class RecordingHostCommandApi : IHostCommandApi
{
    public List<string> Messages { get; } = [];

    public Task NavigateToNodeAsync(long nodeId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task NotifyAsync(string message, CancellationToken cancellationToken = default)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>Serves one catalog snapshot so the plugin resolves the selected entry's stored properties.</summary>
internal sealed class FakeCatalogService : ICatalogService
{
    private readonly IReadOnlyList<CatalogRecord> records;

    public FakeCatalogService(params CatalogRecord[] records) => this.records = records;

    public string? OpenedCatalogPath => null;

    public async IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return record;
        }

        await Task.CompletedTask;
    }

    public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class RecordingFilePicker : IGenDescFilePicker
{
    public List<(string Title, GenDescFileType FileType)> OpenRequests { get; } = [];

    public List<(string Title, string SuggestedFileName, GenDescFileType FileType)> SaveRequests { get; } = [];

    public string? OpenResult { get; set; }

    public string? SaveResult { get; set; }

    public Task<string?> PickOpenAsync(string title, GenDescFileType fileType)
    {
        OpenRequests.Add((title, fileType));
        return Task.FromResult(OpenResult);
    }

    public Task<string?> PickSaveAsync(string title, string suggestedFileName, GenDescFileType fileType)
    {
        SaveRequests.Add((title, suggestedFileName, fileType));
        return Task.FromResult(SaveResult);
    }
}

internal sealed class RecordingDialogApi : IHostDialogService
{
    public List<(string Title, int Width, int Height)> Requests { get; } = [];

    public Task<QuestionResult> ShowAsync(string title, int width, int height,
            Func<Action<QuestionResult>, object> createContent)
    {
        Requests.Add((title, width, height));
        return Task.FromResult(QuestionResult.Cancel);
    }
}

internal static class GenDescTestData
{
    public const string MovieEntryId = "entry-1";

    /// <summary>A catalog file entry carrying the properties a scan and the user would store.</summary>
    public static CatalogRecord Movie(string fileName = "Example.Movie.2024.1080p.mkv",
        string entryId = MovieEntryId)
    {
        var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Title"] = "Example Movie",
            ["Year"] = "2024",
            ["Genre"] = "Action|Drama",
            ["Cast"] = "Actor One|Actor Two",
            ["Plot"] = "A short plot.",
            ["FullName"] = @"C:\media\" + fileName,
            ["LastWriteTime"] = "2024-06-01T12:00:00.0000000Z",
            ["mimetype"] = "video/x-matroska",
            ["ContentType"] = "video/x-matroska"
        };
        return new CatalogRecord(entryId, fileName, CatalogRecordKind.File)
        {
            Size = 9_126_805_504,
            Properties = properties
        };
    }
}
