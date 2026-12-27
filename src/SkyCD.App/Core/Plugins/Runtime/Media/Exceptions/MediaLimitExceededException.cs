using System;

namespace SkyCD.Plugin.Host.Exceptions;

public sealed class MediaLimitExceededException(string limit)
    : Exception($"The media operation exceeded its {limit} limit.");
