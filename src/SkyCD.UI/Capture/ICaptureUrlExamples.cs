using System.Collections.Generic;
using System.Threading.Tasks;

namespace SkyCD.UI.Capture;

/// <summary>Supplies test URLs for the source factory's editable stream picker.</summary>
public interface ICaptureUrlExamples
{
    IReadOnlyList<CaptureUrlOption> CaptureUrlExamples { get; }

    string? CaptureUrlDirectoryAttribution => null;

    Task<IReadOnlyList<CaptureUrlOption>> LoadCaptureUrlExamplesAsync() => Task.FromResult(CaptureUrlExamples);
}

public sealed record CaptureUrlOption(string Label, string Url, double? Latitude = null, double? Longitude = null);
