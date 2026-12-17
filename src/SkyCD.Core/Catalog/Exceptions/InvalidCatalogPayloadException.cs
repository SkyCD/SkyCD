using System;

namespace SkyCD.Core.Catalog.Exceptions;

internal sealed class InvalidCatalogPayloadException()
    : InvalidOperationException("The file format plugin returned an unsupported catalog payload.");
