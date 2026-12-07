using System;

namespace SkyCD.Plugin.Runtime.Exceptions;

public sealed class CatalogPropertyRotationException()
    : InvalidOperationException("The catalog password cannot be changed while any protected property remains locked.");
