using System;

namespace SkyCD.Cli.Exceptions;

internal sealed class CliInvalidJsonCatalogPayloadException()
    : InvalidOperationException("Invalid JSON catalog payload. Expected catalog rows as an array, under 'nodes' or 'items', or as legacy path records under 'entries'.");
