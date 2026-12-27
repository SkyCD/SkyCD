using System;
using System.IO;
using System.Linq;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Localization;

namespace SkyCD.Core.Localization;

/// <summary>Resolves user-facing exception text by CLR type using the host's translation catalogs.</summary>
internal static class ExceptionTranslations
{
    private static readonly string GenericIoExceptionKey = ExceptionTranslationKey.FromType(typeof(IOException));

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

    /// <summary>Tries the owning plugin and core catalogs using only local failure metadata.</summary>
    public static string? FindPluginFailureTranslation(this ILocalizationService localizer, PluginFailure failure) =>
        string.IsNullOrWhiteSpace(failure.TranslationKey)
            ? null
            : FindTranslation(localizer, failure.TranslationKey,
                string.IsNullOrWhiteSpace(failure.PluginId) ? null : localizer.ForPlugin(failure.PluginId),
                failure.TranslationArguments.ToArray(),
                failure.TranslationKey == GenericIoExceptionKey ? "exceptions.plugin_io_failure" : null);

    private static string? FindTranslation(ILocalizationService localizer, Exception exception,
        ILocalizationScope? scope, object[] arguments)
    {
        var key = ExceptionTranslationKey.FromType(exception.GetType());
        if (arguments.Length == 0)
        {
            arguments = ExceptionTranslationKey.GetArguments(exception);
        }

        var fileName = (exception as FileNotFoundException)?.FileName;
        if (arguments.Length == 0 && fileName is { Length: > 0 })
        {
            arguments = [fileName];
        }

        return FindTranslation(localizer, key, scope, arguments,
            fileName is { Length: > 0 } ? key + "_with_file_name" : null);
    }

    private static string? FindTranslation(ILocalizationService localizer, string key,
        ILocalizationScope? scope, object[] arguments, string? detailedCoreKey = null)
    {
        if (scope is not null)
        {
            var pluginText = scope.Format(key, arguments);
            if (pluginText != key)
            {
                return pluginText;
            }
        }

        var core = localizer.ForNamespace("core");
        if (detailedCoreKey is not null)
        {
            var detailedText = core.Format(detailedCoreKey, arguments);
            if (detailedText != detailedCoreKey)
            {
                return detailedText;
            }
        }

        var coreText = core.Format(key, arguments);
        return coreText == key ? null : coreText;
    }
}
