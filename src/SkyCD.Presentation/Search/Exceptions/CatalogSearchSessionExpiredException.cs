using System;

namespace SkyCD.Presentation.Search.Exceptions;

public sealed class CatalogSearchSessionExpiredException()
    : InvalidOperationException("The catalog changed after this search session was opened.");
