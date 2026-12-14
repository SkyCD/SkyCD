using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed record RuntimeSystemInstallation(RuntimeInstallation Installation, Version? ManagerVersion);
