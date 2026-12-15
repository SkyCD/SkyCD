using System;

namespace SkyCD.Core.Catalog;

public sealed class SourceRecordImportException : InvalidOperationException
{
    public SourceRecordImportException() : base("The source record batch is invalid or its writable catalog is unavailable.") { }
}
