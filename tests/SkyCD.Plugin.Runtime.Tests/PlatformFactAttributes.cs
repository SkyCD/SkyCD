using System;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

// Discovery-time conditional skips, following the NativeKeyringFact precedent in
// App.Tests: the CI toolchain reports a test that throws SkipException at runtime
// as failed, so platform-gated tests opt out here and show as Skipped instead of
// passing silently.
internal sealed class WindowsFactAttribute(string? reason = null) : FactAttribute
{
    public override string? Skip
    {
        get => OperatingSystem.IsWindows() ? null : (reason ?? "Requires Windows.");
        set => base.Skip = value;
    }
}

internal sealed class UnixFactAttribute(string? reason = null) : FactAttribute
{
    public override string? Skip
    {
        get => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? null : (reason ?? "Requires Linux or macOS.");
        set => base.Skip = value;
    }
}
