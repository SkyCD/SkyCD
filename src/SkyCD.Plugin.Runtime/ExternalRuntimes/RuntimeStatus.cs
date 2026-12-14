using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed record RuntimeStatus(RuntimeInstallation? Local, IReadOnlyList<RuntimeSystemInstallation> SystemInstallations,
    string? ActiveSystemPath, bool PreferLocal, Version? LocalManagerVersion, string[] PluginIds);
