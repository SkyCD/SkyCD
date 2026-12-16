using System;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Localization;

/// <summary>Provides localized details for catalog writer errors shared across host and plugin assemblies.</summary>
public static class CatalogWriteErrorText
{
    private const string HttpsDotSegment = "SkyCD.FileFormats.Legacy.HttpsDotSegment";

    public static string Describe(Exception error) =>
        error.Data[HttpsDotSegment] is string segment && segment is "." or ".."
            ? LocalizationService.Current.Format(TextKeys.LegacyHttpsDotSegment, segment)
            : LocalizationService.Current.DescribeException(error);
}
