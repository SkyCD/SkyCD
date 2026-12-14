# SkyCD.Files.IconResolver

A .NET 10 library for file-type icons and icons embedded in Windows PE files. It returns PNG data that callers can decode in their own UI framework or use directly.

```csharp
using SkyCD.Files.IconResolver;

ReadOnlyMemory<byte>? pdf = FileIconResolver.ResolveExtension(".pdf", 32);
byte[]? program = await FileIconResolver.ExtractExecutableIconAsync("example.exe", 64);
```

File-type lookup uses desktop associations where available and falls back to built-in artwork. Desktop icons may retain their native dimensions. The returned extension data is shared. Call `ClearCache` after desktop association or theme changes.

PE icon extraction reads the file without running it and works on Windows, Linux, and macOS. It returns null for unsupported files, files over 64 MiB, and files without a usable icon. The range-reader overload supports callers that provide their own bounded streams.

The PE reader and decoder are adapted from [SkyCD.Plugin.Metadata.Executable](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/tree/202e4079653c61cfc99301704713b668b18f5bb8), copyright © 2026 SkyCD contributors, under the MIT license.
