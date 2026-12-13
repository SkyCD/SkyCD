using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed record RuntimeStatus(RuntimeInstallation? Local, RuntimeInstallation? System, bool PreferLocal,
    Version? LocalManagerVersion, Version? SystemManagerVersion, string[] PluginIds);
