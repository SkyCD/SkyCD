using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class SourceRecordImportException : InvalidOperationException
{
    public SourceRecordImportException() : base("The source record batch is invalid or its writable catalog is unavailable.") { }
}
