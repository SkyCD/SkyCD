using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.UI.Capture;

/// <summary>Optional source factory support for an inline stream of annotated preview frames.</summary>
public interface ILiveCapturePreview
{
    Task StreamPreviewAsync(SourceConfiguration source, Func<SourcePreviewResult, Task> publish,
        CancellationToken cancellationToken);
}
