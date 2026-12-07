using System;

namespace SkyCD.Plugin.Runtime.Exceptions;

public sealed class CatalogProtectionPasswordRequiredException()
    : InvalidOperationException("Set a catalog protection password before saving protected properties.");
