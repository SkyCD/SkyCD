using System;
using SkyCD.FileFormats;

namespace SkyCD.UI.Localization;

/// <summary>Provides localized details for catalog writer errors shared across host and plugin assemblies.</summary>
public static class CatalogWriteErrorText
{
    public static string Describe(Exception error) =>
        error.Data[LegacyWriteErrorData.HttpsDotSegment] is string segment && segment is "." or ".."
            ? LocalizationService.Current.Format(TextKeys.LegacyHttpsDotSegment, segment)
            : LocalizationService.Current.DescribeException(error);
}
