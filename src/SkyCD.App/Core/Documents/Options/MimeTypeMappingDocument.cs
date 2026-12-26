using System.Collections.Generic;

namespace SkyCD.Documents;

public sealed class MimeTypeMappingDocument
{
    public string MimeType { get; set; } = string.Empty;

    // An empty list removes a discovered mapping from the user's registry.
    public List<string> Extensions { get; set; } = [];
}
