using System;
using System.IO;
using System.Runtime.InteropServices;
using SkyCD.App.InternetSources;
using Xunit;
using static SkyCD.App.InternetSources.MacFilePromiseDrag;

namespace SkyCD.App.Tests;

public sealed class MacFilePromiseTests
{
    [MacFact]
    public void FileCoordinatorSuppliesThePromiseDestination()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // The test runner doesn't start Avalonia, which normally loads Foundation.
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var directory = Directory.CreateTempSubdirectory("skycd-mac-promise-");
        var pool = Send(Class("NSAutoreleasePool"), Sel("new"));
        try
        {
            var destination = Path.Combine(directory.FullName, "promised.txt");
            var url = Send(Class("NSURL"), Sel("fileURLWithPath:"), MacFilePromiseDrag.Text(destination));
            var nativeError = MacFilePromiseCoordinator.Write(url, path => File.WriteAllText(path, "promised"), out var error);

            Assert.Null(error);
            Assert.Equal(IntPtr.Zero, nativeError);
            Assert.Equal("promised", File.ReadAllText(destination));
        }
        finally
        {
            Send(pool, Sel("drain"));
            directory.Delete(recursive: true);
        }
    }

    private sealed class MacFactAttribute : FactAttribute
    {
        public MacFactAttribute()
        {
            Skip = OperatingSystem.IsMacOS() ? null : "Requires macOS Foundation.";
        }
    }
}
