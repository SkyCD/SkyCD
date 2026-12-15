using OpticalDevice = SkyCD.IO.OpticalDrives.OpticalDrives;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App;

/// <summary>
/// Ejects the scanned medium through the operating system. Ejection is best-effort: unsupported platforms and
/// drives report <see cref="MediaEjectionOutcome.PlatformUnsupported"/> or <see cref="MediaEjectionOutcome.Failed"/>
/// instead of throwing, so a finished scan never ends in an error because of it.
/// </summary>
public sealed class SystemMediaEjector : IMediaEjector
{
    public bool IsPlatformSupported => OpticalDevice.IsSupported;

    public MediaEjectionSupport GetSupport(string? source)
    {
        if (!IsPlatformSupported)
            return MediaEjectionSupport.PlatformUnsupported;

        return IsEjectableSource(source) ? MediaEjectionSupport.Supported : MediaEjectionSupport.SourceUnsupported;
    }

    public MediaEjectionOutcome Eject(string? source) =>
        GetSupport(source) switch
        {
            MediaEjectionSupport.PlatformUnsupported => MediaEjectionOutcome.PlatformUnsupported,
            MediaEjectionSupport.SourceUnsupported => MediaEjectionOutcome.NotApplicable,
            _ => OpticalDevice.TryEject(source) ? MediaEjectionOutcome.Ejected : MediaEjectionOutcome.Failed
        };

    public static bool IsEjectableSource(string? source) => OpticalDevice.IsDeviceAddress(source);
}
