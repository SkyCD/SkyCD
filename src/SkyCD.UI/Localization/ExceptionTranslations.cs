using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SkyCD.UI.Localization;

/// <summary>Resolves user-facing exception text by CLR type using the host's translation catalogs.</summary>
public static class ExceptionTranslations
{
    /// <summary>Returns a translation or the original exception message.</summary>
    public static string DescribeException(this ILocalizationService localizer, Exception exception) =>
        localizer.FindExceptionTranslation(exception) ?? exception.Message;

    /// <summary>Tries the owning plugin's catalog, then the core catalog.</summary>
    public static string? FindExceptionTranslation(this ILocalizationService localizer, Exception exception, string? pluginId = null)
    {
        var type = exception.GetType();
        if (type.IsGenericType)
        {
            type = type.GetGenericTypeDefinition();
        }

        var segments = (type.FullName ?? type.Name).Split(['.', '+']);
        var key = "exceptions." + string.Join('.', segments.Select(JsonNamingPolicy.SnakeCaseLower.ConvertName));
        object[] arguments = exception is FileNotFoundException { FileName: { Length: > 0 } fileName }
            ? [fileName]
            : [];

        if (pluginId is not null)
        {
            var pluginText = localizer.ForPlugin(pluginId).Format(key, arguments);
            if (pluginText != key)
            {
                return pluginText;
            }
        }

        var coreText = localizer.ForNamespace("core").Format(key, arguments);
        return coreText == key ? null : coreText;
    }
}
