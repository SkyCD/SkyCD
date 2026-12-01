using System;

namespace SkyCD.Cli.Exceptions;

internal sealed class CliInvalidJsonCatalogPayloadException()
    : InvalidOperationException("Invalid JSON catalog payload. Expected an array of catalog entries or an object containing a 'nodes' or 'items' array.");
