using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.FileFormats;
using SkyCD.SDK.Capabilities.FileFormats;

using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Localization;

/// <summary>
/// Renders loss-assessment items as localized, user-facing dialog lines.
/// </summary>
public static class CatalogDataLossText
{
    private const string OlderReaderCompatibility = "propertyNameOlderReaderCompatibility";
    private const string OlderReaderCompatibilityUnchecked = "propertyNameOlderReaderCompatibilityUnchecked";

    public static bool HasCompatibilityAdvisory(IReadOnlyList<FileFormatDataLossItem> items) =>
        items.Any(item => item.Category == FileFormatDataLossCategories.Entries &&
            item.Name is OlderReaderCompatibility or OlderReaderCompatibilityUnchecked);
    public static IReadOnlyList<string> BuildLines(IReadOnlyList<FileFormatDataLossItem> items)
    {
        var localization = LocalizationService.Current;
        var lines = new List<string>(items.Count);
        foreach (var item in items)
        {
            var category = DescribeCategory(item.Category);
            var name = DescribeName(item.Category, item.Name);
            lines.Add(string.IsNullOrWhiteSpace(item.Sample)
                ? localization.Format(AppUiKeys.DataLossItemLine, category, name, item.AffectedCount)
                : localization.Format(AppUiKeys.DataLossItemLineWithSample, category, name, item.AffectedCount,
                    item.Sample));
        }

        return lines;
    }

    private static string DescribeCategory(string category) => category switch
    {
        FileFormatDataLossCategories.Entries => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryEntries),
        FileFormatDataLossCategories.Collections => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryCollections),
        "tags" => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryTags),
        FileFormatDataLossCategories.Statuses => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryStatuses),
        FileFormatDataLossCategories.Loans => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryLoans),
        FileFormatDataLossCategories.Borrowers => LocalizationService.Current.Get(AppUiKeys.DataLossCategoryBorrowers),
        "locations" => LocalizationService.Current.Get(AppUiKeys.PhysicalLocation),
        FileFormatDataLossCategories.ScanExclusions =>
            LocalizationService.Current.Get(AppUiKeys.DataLossCategoryScanExclusions),
        FileFormatDataLossCategories.AiScanExclusions =>
            LocalizationService.Current.Get(AppUiKeys.DataLossCategoryAiScanExclusions),
        _ => category
    };

    private static string DescribeName(string category, string name)
    {
        if (category == FileFormatDataLossCategories.Entries)
        {
            return DescribeEntryField(name);
        }

        var localization = LocalizationService.Current;
        return name switch
        {
            "virtualCollections" => localization.Get(AppUiKeys.DataLossVirtualCollections),
            "tagDefinitions" => localization.Get(AppUiKeys.DataLossTagDefinitions),
            "statusDefinitions" => localization.Get(AppUiKeys.DataLossStatusDefinitions),
            "locationDefinitions" => localization.Get(AppUiKeys.DataLossLocationDefinitions),
            "customRules" => localization.Get(AppUiKeys.DataLossScanRules),
            "customMimeTypes" => localization.Get(AppUiKeys.DataLossAiExclusions),
            "activeLoans" => localization.Get(AppUiKeys.DataLossActiveLoans),
            "contacts" => localization.Get(AppUiKeys.DataLossContacts),
            _ => name
        };
    }

    private static string DescribeEntryField(string name)
    {
        var localization = LocalizationService.Current;
        if (name.StartsWith(FileFormatDataLossFields.PropertyKeyPrefix, StringComparison.Ordinal))
        {
            return localization.Format(AppUiKeys.DataLossFieldProperty,
                name[FileFormatDataLossFields.PropertyKeyPrefix.Length..]);
        }

        return name switch
        {
            FileFormatDataLossFields.Id => localization.Get(AppUiKeys.DataLossFieldId),
            FileFormatDataLossFields.ParentId => localization.Get(AppUiKeys.DataLossFieldParentId),
            FileFormatDataLossFields.Kind => localization.Get(AppUiKeys.DataLossFieldKind),
            FileFormatDataLossFields.Size => localization.Get(AppUiKeys.DataLossFieldSize),
            LegacyCaseLossNames.FileFolderConflict => localization.Get(AppUiKeys.DataLossFieldLegacyFileFolderConflict),
            LegacyCaseLossNames.NormalizedPathCollision => localization.Get(AppUiKeys.DataLossFieldLegacyNormalizedPathCollision),
            LegacyCaseLossNames.BlankAncestor => localization.Get(AppUiKeys.DataLossFieldLegacyBlankAncestor),
            LegacyCaseLossNames.PathCaseCollision => localization.Get(AppUiKeys.DataLossFieldLegacyPathCaseCollision),
            LegacyCaseLossNames.SizeShapedPath => localization.Get(AppUiKeys.DataLossFieldLegacySizeShapedPath),
            // Older providers used English labels as identifiers.
            FileFormatDataLossFields.Windows1252Names or "Entry names changed by Windows-1252 encoding" => localization.Get(AppUiKeys.DataLossFieldWindows1252Names),
            FileFormatDataLossFields.LegacyNetworkKinds or "Network entry kinds cannot be reliably retained" => localization.Get(AppUiKeys.DataLossFieldLegacyNetworkKinds),
            FileFormatDataLossFields.LegacyDirectorySizes or "Stored folder sizes" => localization.Get(AppUiKeys.DataLossFieldLegacyDirectorySizes),
            FileFormatDataLossFields.SizePrecision or "Size precision" => localization.Get(AppUiKeys.DataLossFieldSizePrecision),
            FileFormatDataLossFields.LegacyReservedPathSyntax or "Entry names changed by legacy path syntax" => localization.Get(AppUiKeys.DataLossFieldLegacyPathNames),
            FileFormatDataLossFields.Status => localization.Get(AppUiKeys.DataLossFieldStatus),
            FileFormatDataLossFields.ContentsState => localization.Get(AppUiKeys.DataLossFieldContentsState),
            FileFormatDataLossFields.Properties => localization.Get(AppUiKeys.DataLossFieldProperties),
            "propertyNameCollisions" => localization.Get(AppUiKeys.DataLossFieldPropertyNameCollisions),
            OlderReaderCompatibility => localization.Get(AppUiKeys.DataLossFieldPropertyNameOlderReaderCompatibility),
            OlderReaderCompatibilityUnchecked => localization.Get(AppUiKeys.DataLossFieldPropertyNameOlderReaderCompatibilityUnchecked),
            _ => name
        };
    }
}
