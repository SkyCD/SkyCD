using System;

namespace SkyCD.Plugin.Metadata.Ai.Exceptions;

internal sealed class NoDescriptionInputException()
    : InvalidOperationException("No permitted content is available for the selected AI service.");
