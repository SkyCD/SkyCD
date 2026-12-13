using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed record RuntimeRequirement(RuntimeKind Kind, Version? Minimum, Version? MaximumExclusive);
