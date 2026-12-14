using System;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed record RuntimeInstallation(string ExecutablePath, Version Version, string PackageManagerPath);
