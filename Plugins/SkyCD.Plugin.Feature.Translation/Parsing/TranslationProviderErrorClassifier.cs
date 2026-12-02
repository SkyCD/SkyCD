using System;
using System.Net;

namespace SkyCD.Plugin.Feature.Translation.Parsing;

internal static class TranslationProviderErrorClassifier
{
    public static bool IsUnsupportedTargetLanguage(HttpStatusCode statusCode, string responseBody)
    {
        if (statusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
        {
            return false;
        }

        var identifiesLanguage = responseBody.Contains("language", StringComparison.OrdinalIgnoreCase) ||
                                 responseBody.Contains("target_lang", StringComparison.OrdinalIgnoreCase) ||
                                 responseBody.Contains("target", StringComparison.OrdinalIgnoreCase);
        var rejectsValue = responseBody.Contains("unsupported", StringComparison.OrdinalIgnoreCase) ||
                           responseBody.Contains("not supported", StringComparison.OrdinalIgnoreCase) ||
                           responseBody.Contains("invalid", StringComparison.OrdinalIgnoreCase);

        return identifiesLanguage && rejectsValue;
    }
}
