using System;

namespace SkyCD.Presentation.Catalog;

internal sealed class InvalidCatalogPayloadException()
    : InvalidOperationException("The file format plugin returned an unsupported catalog payload.");
