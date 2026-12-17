using System;
using System.IO;
using System.Linq;
using Xunit;

namespace SkyCD.TestSupport;

// Discovery-time conditional skips, following the NativeKeyringFact precedent in
// App.Tests: the CI toolchain reports a test that throws SkipException at runtime
// as failed, so platform-gated tests opt out here and show as Skipped instead of
// passing silently.
public sealed class WindowsFactAttribute(string? reason = null) : FactAttribute
{
    public override string? Skip
    {
        get => OperatingSystem.IsWindows() ? null : (reason ?? "Requires Windows.");
        set => base.Skip = value;
    }
}

public sealed class WindowsTheoryAttribute(string? reason = null) : TheoryAttribute
{
    public override string? Skip
    {
        get => OperatingSystem.IsWindows() ? null : (reason ?? "Requires Windows.");
        set => base.Skip = value;
    }
}

public sealed class UnixFactAttribute(string? reason = null) : FactAttribute
{
    public override string? Skip
    {
        get => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? null : (reason ?? "Requires Linux or macOS.");
        set => base.Skip = value;
    }
}

public sealed class RequiresPwshFactAttribute(string? reason = null) : FactAttribute
{
    public override string? Skip
    {
        get => IsPwshOnPath() ? null : (reason ?? "Requires PowerShell 7 (pwsh) on PATH.");
        set => base.Skip = value;
    }

    private static bool IsPwshOnPath()
    {
        var fileName = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path.Split(Path.PathSeparator).Any(directory =>
        {
            try
            {
                return File.Exists(Path.Combine(directory.Trim(), fileName));
            }
            catch
            {
                return false;
            }
        });
    }
}
