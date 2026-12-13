using System;
using System.Text;

namespace SkyCD.Presentation.Localization;

/// <summary>Translation keys for reusable controls and document type choices.</summary>
public static class ExtraKeys
{
    public const string Select = "core.common.select";
    public const string TypePrefix = "core.column.entry_type.";

    /// <summary>Catalog key for a document type name such as <c>File</c> or <c>Network Folder</c>.</summary>
    public static string TypeKey(string name) =>
        TypePrefix + ToSnake(name.Replace(" ", string.Empty, StringComparison.Ordinal));

    private static string ToSnake(string value)
    {
        var builder = new StringBuilder(value.Length + 4);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsUpper(character) && builder.Length > 0)
            {
                var previous = value[index - 1];
                var nextIsLower = index + 1 < value.Length && char.IsLower(value[index + 1]);
                if (char.IsLower(previous) || char.IsDigit(previous) || (char.IsUpper(previous) && nextIsLower))
                {
                    builder.Append('_');
                }
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }
}
