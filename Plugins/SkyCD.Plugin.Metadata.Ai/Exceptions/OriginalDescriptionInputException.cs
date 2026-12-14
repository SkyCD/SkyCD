using System;

namespace SkyCD.Plugin.Metadata.Ai.Exceptions;

internal sealed class OriginalDescriptionInputException(string fileName)
    : InvalidOperationException($"The original file '{fileName}' is unavailable or unsupported by the selected AI service.");
