using System;
using System.Collections.Generic;
using System.IO;

namespace SkyCD.Plugin.Feature.Split.Exceptions;

/// <summary>Split could not remove every file it staged or published after an unsuccessful run.</summary>
public sealed class SplitCleanupException : IOException
{
    internal SplitCleanupException(Exception originalFailure, IReadOnlyList<(string Path, Exception Error)> failures)
        : base("Some Split output files could not be removed.", originalFailure)
    {
        OriginalFailure = originalFailure;
        Failures = failures;
    }

    public Exception OriginalFailure { get; }

    public IReadOnlyList<(string Path, Exception Error)> Failures { get; }
}
