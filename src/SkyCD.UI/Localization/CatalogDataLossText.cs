using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.FileFormats;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.UI.Localization;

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
                ? localization.Format(UiKeys.DataLossItemLine, category, name, item.AffectedCount)
                : localization.Format(UiKeys.DataLossItemLineWithSample, category, name, item.AffectedCount,
                    item.Sample));
        }

        return lines;
    }

    private static string DescribeCategory(string category) => category switch
    {
        FileFormatDataLossCategories.Entries => LocalizationService.Current.Get(UiKeys.DataLossCategoryEntries),
        FileFormatDataLossCategories.Collections => LocalizationService.Current.Get(UiKeys.DataLossCategoryCollections),
        "tags" => LocalizationService.Current.Get(UiKeys.DataLossCategoryTags),
        FileFormatDataLossCategories.Statuses => LocalizationService.Current.Get(UiKeys.DataLossCategoryStatuses),
        FileFormatDataLossCategories.Loans => LocalizationService.Current.Get(UiKeys.DataLossCategoryLoans),
        FileFormatDataLossCategories.Borrowers => LocalizationService.Current.Get(UiKeys.DataLossCategoryBorrowers),
        "locations" => LocalizationService.Current.Get(UiKeys.PhysicalLocation),
        FileFormatDataLossCategories.ScanExclusions =>
            LocalizationService.Current.Get(UiKeys.DataLossCategoryScanExclusions),
        FileFormatDataLossCategories.AiScanExclusions =>
            LocalizationService.Current.Get(UiKeys.DataLossCategoryAiScanExclusions),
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
            "virtualCollections" => localization.Get(UiKeys.DataLossVirtualCollections),
            "tagDefinitions" => localization.Get(UiKeys.DataLossTagDefinitions),
            "statusDefinitions" => localization.Get(UiKeys.DataLossStatusDefinitions),
            "locationDefinitions" => localization.Get(UiKeys.DataLossLocationDefinitions),
            "customRules" => localization.Get(UiKeys.DataLossScanRules),
            "customMimeTypes" => localization.Get(UiKeys.DataLossAiExclusions),
            "activeLoans" => localization.Get(UiKeys.DataLossActiveLoans),
            "contacts" => localization.Get(UiKeys.DataLossContacts),
            _ => name
        };
    }

    private static string DescribeEntryField(string name)
    {
        var localization = LocalizationService.Current;
        if (name.StartsWith(FileFormatDataLossFields.PropertyKeyPrefix, StringComparison.Ordinal))
        {
            return localization.Format(UiKeys.DataLossFieldProperty,
                name[FileFormatDataLossFields.PropertyKeyPrefix.Length..]);
        }

        return name switch
        {
            FileFormatDataLossFields.Id => localization.Get(UiKeys.DataLossFieldId),
            FileFormatDataLossFields.ParentId => localization.Get(UiKeys.DataLossFieldParentId),
            FileFormatDataLossFields.Kind => localization.Get(UiKeys.DataLossFieldKind),
            FileFormatDataLossFields.Size => localization.Get(UiKeys.DataLossFieldSize),
            LegacyCaseLossNames.FileFolderConflict => localization.Get(UiKeys.DataLossFieldLegacyFileFolderConflict),
            LegacyCaseLossNames.NormalizedPathCollision => localization.Get(UiKeys.DataLossFieldLegacyNormalizedPathCollision),
            LegacyCaseLossNames.BlankAncestor => localization.Get(UiKeys.DataLossFieldLegacyBlankAncestor),
            LegacyCaseLossNames.PathCaseCollision => localization.Get(UiKeys.DataLossFieldLegacyPathCaseCollision),
            LegacyCaseLossNames.SizeShapedPath => localization.Get(UiKeys.DataLossFieldLegacySizeShapedPath),
            // Older providers used English labels as identifiers.
            FileFormatDataLossFields.Windows1252Names or "Entry names changed by Windows-1252 encoding" => localization.Get(UiKeys.DataLossFieldWindows1252Names),
            FileFormatDataLossFields.LegacyNetworkKinds or "Network entry kinds cannot be reliably retained" => localization.Get(UiKeys.DataLossFieldLegacyNetworkKinds),
            FileFormatDataLossFields.LegacyDirectorySizes or "Stored folder sizes" => localization.Get(UiKeys.DataLossFieldLegacyDirectorySizes),
            FileFormatDataLossFields.SizePrecision or "Size precision" => localization.Get(UiKeys.DataLossFieldSizePrecision),
            FileFormatDataLossFields.LegacyReservedPathSyntax or "Entry names changed by legacy path syntax" => localization.Get(UiKeys.DataLossFieldLegacyPathNames),
            FileFormatDataLossFields.Status => localization.Get(UiKeys.DataLossFieldStatus),
            FileFormatDataLossFields.ContentsState => localization.Get(UiKeys.DataLossFieldContentsState),
            FileFormatDataLossFields.Properties => localization.Get(UiKeys.DataLossFieldProperties),
            "propertyNameCollisions" => localization.Get(UiKeys.DataLossFieldPropertyNameCollisions),
            OlderReaderCompatibility => localization.Get(UiKeys.DataLossFieldPropertyNameOlderReaderCompatibility),
            OlderReaderCompatibilityUnchecked => localization.Get(UiKeys.DataLossFieldPropertyNameOlderReaderCompatibilityUnchecked),
            _ => name
        };
    }
}
