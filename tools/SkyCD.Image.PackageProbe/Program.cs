using SkyCD.Image.PackageProbe;
using System.Runtime.InteropServices;

if (args.Length != 1 || !OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
    throw new InvalidDataException("The installed Image probe requires a package path and Windows x64.");
await ImagePackageProbe.RunAsync(args[0]);
Console.WriteLine("Selected Image package passed installed SVG/SVGZ validation.");
