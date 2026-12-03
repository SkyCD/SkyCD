using SkyCD.SDK.Capabilities.Media;

// A counterfeit installed plugin exercises the trusted probe without source checkout or native libraries.
namespace SkyCD.Plugin.Metadata.Image;

public sealed class VectorImagePlugin : IMediaMetadataCapability
{
    public MediaDescriptor Descriptor => throw new NotSupportedException();
    public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source, IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
    {
        var width = Environment.GetEnvironmentVariable("SKYCD_PROBE_TEST_DEFECT") == "metadata" ? 0 : 320;
        return Task.FromResult(new MediaExtractionResult([
            new("Format", MediaMetadataType.Text, Text: item.Extension[1..]),
            new("Width", MediaMetadataType.Integer, Integer: width),
            new("Height", MediaMetadataType.Integer, Integer: 180)]));
    }
}

public sealed class VectorImagePreviewPlugin : IMediaPreviewCapability
{
    public MediaDescriptor Descriptor => throw new NotSupportedException();
    public Task<MediaPreviewResult> GeneratePreviewAsync(MediaItem item, IMediaSource source, IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
    {
        var defect = Environment.GetEnvironmentVariable("SKYCD_PROBE_TEST_DEFECT");
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 8, 8, 0, 180, 1, 64, 1];
        if (defect == "different" && item.Extension == ".svgz")
            jpeg[11] = 2;
        if (defect == "dimensions")
            jpeg[10] = 0;
        return Task.FromResult(new MediaPreviewResult(defect == "empty" ? [] :
            [new(defect == "mime" ? "image/png" : "image/jpeg", jpeg)]));
    }
}
