using System;

namespace SkyCD.Plugin.Host.Exceptions;

public sealed class UnsupportedGatheredPropertyException(string key)
    : Exception($"The gathered property '{key}' has an unsupported key or value.");
