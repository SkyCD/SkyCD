using System.Collections.Generic;

namespace SkyCD.Documents;

public sealed class RequiredFieldRuleDocument
{
    public string FileType { get; set; } = string.Empty;

    public List<string> Fields { get; set; } = [];
}
