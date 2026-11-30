using System;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class AiTargetUnavailableException(string targetId)
    : InvalidOperationException($"The AI generation target '{targetId}' is unavailable.");
