using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.ConfigFiles.Exceptions;
using SkyCD.Plugin.Metadata.ConfigFiles.Export;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;
using SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

namespace SkyCD.Plugin.Metadata.ConfigFiles;

/// <summary>
/// Draws a structure-aware first page at index time. The priority sits above the text plugin's plain page so
/// the list thumbnail uses this image. A missing rasterizer omits the artifact and leaves metadata intact.
/// </summary>
public sealed class ConfigFilesPreviewPlugin : IMediaPreviewCapability
{
    private const string ThumbnailContentType = "image/png";

    /// <summary>Above the text plugin's default, so this page wins the list thumbnail.</summary>
    internal const int PreviewPriority = 10;

    private readonly ConfigFilesPluginOptions options;
    private readonly IConfigFilesThumbnailRenderer renderer;

    public ConfigFilesPreviewPlugin()
        : this(ConfigFilesPluginOptions.Default, new SkiaConfigFilesThumbnailRenderer())
    {
    }

    public ConfigFilesPreviewPlugin(ConfigFilesPluginOptions options)
        : this(options, new SkiaConfigFilesThumbnailRenderer())
    {
    }

    /// <summary>Hosts and tests may supply their own renderer.</summary>
    public ConfigFilesPreviewPlugin(ConfigFilesPluginOptions options, IConfigFilesThumbnailRenderer renderer)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
    }

    public MediaDescriptor Descriptor =>
        new(ConfigFilesSchema.Extensions, ConfigFilesSchema.ContentTypes, ConfigFilesSchema.Preview,
            Priority: PreviewPriority, IndexTimePreview: true);

    public async Task<MediaPreviewResult> GeneratePreviewAsync(
        MediaItem item,
        IMediaSource source,
        IProgress<MediaProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        var reader = ConfigFilesDocumentReader.Resolve(item);
        if (reader is not (YamlFormatReader or TomlFormatReader))
        {
            return new MediaPreviewResult([]);
        }

        byte[] bytes;
        try
        {
            bytes = await ConfigFilesSourceReader
                .ReadAsync(item, source, options.MaxSourceBytes, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ConfigFilesSourceTooLargeException)
        {
            return new MediaPreviewResult([]);
        }

        if (bytes.Length == 0)
        {
            return new MediaPreviewResult([]);
        }

        progress?.Report(new MediaProgress(0.4));
        var facts = reader.Read(bytes, options, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (!facts.Valid || facts.Lines.Count == 0 || !renderer.IsAvailable)
        {
            progress?.Report(new MediaProgress(1));
            return new MediaPreviewResult([]);
        }

        progress?.Report(new MediaProgress(0.8));
        var png = await renderer.RenderAsync(facts.Lines, options.MaxThumbnailDimension, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new MediaProgress(1));

        if (png is null || png.Length == 0)
        {
            return new MediaPreviewResult([]);
        }

        return new MediaPreviewResult([new MediaPreviewArtifact(ThumbnailContentType, png)]);
    }
}
