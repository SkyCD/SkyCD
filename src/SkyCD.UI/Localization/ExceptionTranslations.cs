using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SkyCD.UI.Localization;

/// <summary>Resolves user-facing exception text by CLR type using the host's translation catalogs.</summary>
public static class ExceptionTranslations
{
    /// <summary>Returns a translation or the original exception message.</summary>
    public static string DescribeException(this ILocalizationService localizer, Exception exception, params object[] arguments) =>
        FindTranslation(localizer, exception, null, arguments) ?? exception.Message;

    /// <summary>Describes a failure using the supplied catalog and typed template arguments.</summary>
    public static string DescribeExceptionInNamespace(this ILocalizationService localizer, Exception exception,
        string namespaceName, params object[] arguments) =>
        FindTranslation(localizer, exception, localizer.ForNamespace(namespaceName), arguments) ?? exception.Message;

    /// <summary>Tries the owning plugin's catalog, then the core catalog.</summary>
    public static string? FindExceptionTranslation(this ILocalizationService localizer, Exception exception, string? pluginId = null) =>
        FindTranslation(localizer, exception, pluginId is null ? null : localizer.ForPlugin(pluginId), []);

    private static string? FindTranslation(ILocalizationService localizer, Exception exception,
        ILocalizationScope? scope, object[] arguments)
    {
        var type = exception.GetType();
        if (type.IsGenericType)
        {
            type = type.GetGenericTypeDefinition();
        }

        var segments = (type.FullName ?? type.Name).Split(['.', '+']);
        var key = "exceptions." + string.Join('.', segments.Select(JsonNamingPolicy.SnakeCaseLower.ConvertName));
        if (arguments.Length == 0 && exception is FileNotFoundException { FileName: { Length: > 0 } fileName })
        {
            arguments = [fileName];
        }

        if (scope is not null)
        {
            var pluginText = scope.Format(key, arguments);
            if (pluginText != key)
            {
                return pluginText;
            }
        }

        var core = localizer.ForNamespace("core");
        if (exception is FileNotFoundException { FileName: { Length: > 0 } })
        {
            var namedKey = key + "_with_file_name";
            var namedText = core.Format(namedKey, arguments);
            if (namedText != namedKey)
            {
                return namedText;
            }
        }

        var coreText = core.Format(key, arguments);
        return coreText == key ? null : coreText;
    }
}
