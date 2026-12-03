using System.IO;
using System.Reflection.PortableExecutable;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class StartupSubsystemTests
{
    [Fact]
    public void DesktopEntryPointUsesWindowsGuiSubsystem()
    {
        using var assembly = File.OpenRead(typeof(Program).Assembly.Location);
        using var reader = new PEReader(assembly);

        Assert.Equal(Subsystem.WindowsGui, reader.PEHeaders.PEHeader?.Subsystem);
    }
}
