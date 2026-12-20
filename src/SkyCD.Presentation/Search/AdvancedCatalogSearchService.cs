using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using Humanizer;
using SkyCD.Core.Catalog;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Search.Exceptions;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Exceptions;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.Search;

/// <summary>
/// Repository-backed typed evaluation of <see cref="AdvancedCatalogQuery"/>.
/// </summary>
/// <remarks>
/// Semantics (version 1):
/// <list type="bullet">
/// <item>Text comparisons use ordinal case-insensitive matching on stored values, never on localized display strings.</item>
/// <item>Missing values only match <see cref="AdvancedCatalogOperator.IsMissing"/>; every other operator returns false for them.</item>
/// <item>Date comparisons compare instants (<see cref="DateTimeOffset.UtcDateTime"/>); offsets and time zones do not affect equality.</item>
/// <item>Numeric comparisons use raw stored numbers with invariant parsing; byte units (B/KB/MB/GB/TB) convert, other units require an exact unit match.</item>
/// <item>Unknown plugin/metadata keys evaluate safely: they match <c>IsMissing</c> and never throw.</item>
/// </list>
/// Results are deterministically ordered by full path (ordinal ignore-case) then id (ordinal),
/// support <see cref="AdvancedCatalogQuery.Skip"/>/<see cref="AdvancedCatalogQuery.Take"/> pagination,
/// and honor <see cref="CancellationToken"/> throughout evaluation.
/// </remarks>
public static class AdvancedCatalogSearchService
{
    public const int MaxTake = 1000;

    /// <summary>Raw typed metadata per entry (stored payloads, not display strings). Unknown keys are simply absent.</summary>
    public delegate IReadOnlyDictionary<string, object?> MetadataLookup(CatalogDocument document);

    public static IReadOnlyList<CatalogFindResult> Search(
        CatalogSearchIndex index,
        AdvancedCatalogQuery query,
        MetadataLookup? metadataLookup = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<IDetailsColumn>? contributedFields = null,
        Func<CatalogDocument, CatalogItem>? projectItem = null) =>
        Search(index, query, metadataLookup, cancellationToken, out _, contributedFields, projectItem);

    internal static IReadOnlyList<CatalogFindResult> Search(
        CatalogSearchIndex index,
        AdvancedCatalogQuery query,
        MetadataLookup? metadataLookup,
        CancellationToken cancellationToken,
        out int totalMatches,
        IReadOnlyList<IDetailsColumn>? contributedFields = null,
        Func<CatalogDocument, CatalogItem>? projectItem = null)
    {
        var ordered = SearchAll(index, query, metadataLookup, cancellationToken, contributedFields, projectItem: projectItem);
        totalMatches = ordered.Count;
        return ordered.Skip(query.Skip).Take(query.Take).ToArray();
    }

    internal static IReadOnlyList<CatalogFindResult> SearchAll(
        CatalogSearchIndex index,
        AdvancedCatalogQuery query,
        MetadataLookup? metadataLookup = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<IDetailsColumn>? contributedFields = null,
        ICatalogSearchFieldProvider? quickFindFieldProvider = null,
        Func<CatalogDocument, CatalogItem>? projectItem = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        Validate(query);

        var contributed = BuildContributedFilters(query.Root, contributedFields,
            projectItem ?? (static document => CatalogItemProjection.Read(document)));

        var quickFindLookup = ContainsQuickFindPredicate(query.Root) ? quickFindFieldProvider?.OpenLookup() : null;
        var candidates = index.GetScopeCandidates(query.Scope);

        // Apply duplicate/unique classification as a pre-filter before predicates.
        if (query.DuplicateFilter != DuplicateFilterMode.None)
        {
            candidates = ClassifyByDuplicateStatus(index, candidates, query, metadataLookup, cancellationToken);
        }

        var matches = new List<(CatalogFindResult Result, string SortPath)>(candidates.Count);
        var checkedCount = 0;

        foreach (var document in candidates)
        {
            if ((++checkedCount & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            IReadOnlyDictionary<string, object?> metadata =
                metadataLookup?.Invoke(document) ?? (IReadOnlyDictionary<string, object?>)document.Properties;
            var fullPath = index.GetFullPath(document.Id);
            if (MatchesGroup(query.Root, document, fullPath, metadata, contributed, quickFindLookup, cancellationToken))
            {
                matches.Add((CatalogFindResult.FromPath(document, fullPath), fullPath));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return SortMatches(
            matches.Select(match => match.Result).ToArray(), query.SortKey, query.SortDescending);
    }

    internal static IReadOnlyList<CatalogFindResult> SortMatches(
        IReadOnlyList<CatalogFindResult> matches,
        AdvancedFindSortKey sortKey,
        bool descending)
    {
        if (matches.Count == 0)
        {
            return matches;
        }

        IOrderedEnumerable<CatalogFindResult> ordered = sortKey switch
        {
            AdvancedFindSortKey.Name => matches
                .OrderBy(static match => match.Document.Name, StringComparer.OrdinalIgnoreCase),
            AdvancedFindSortKey.Size => matches
                .OrderBy(static match => match.Document.Size),
            AdvancedFindSortKey.Type => matches
                .OrderBy(static match => match.Document.Type.ToString(), StringComparer.Ordinal),
            AdvancedFindSortKey.Status => matches
                .OrderBy(static match => match.Document.Status is null, Comparer<bool>.Default)
                .ThenBy(static match => match.Document.Status, StringComparer.OrdinalIgnoreCase),
            _ => matches
                .OrderBy(static match => match.FullPath, StringComparer.OrdinalIgnoreCase)
        };

        ordered = ordered
            .ThenBy(static match => match.FullPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static match => match.Document.Id, StringComparer.Ordinal);
        var sorted = ordered.ToArray();
        if (descending)
        {
            Array.Reverse(sorted);
        }

        return sorted;
    }

    internal static bool ContainsQuickFindPredicate(CatalogQueryGroup group) =>
        group.Predicates.Any(predicate => predicate.Field == AdvancedCatalogField.QuickFind)
        || group.Groups.Any(ContainsQuickFindPredicate);

    public static void Validate(AdvancedCatalogQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Version != AdvancedCatalogQuery.CurrentVersion)
        {
            throw new AdvancedCatalogQueryException(
                "Unsupported query version '{0}'. Expected version '{1}'.",
                query.Version,
                AdvancedCatalogQuery.CurrentVersion);
        }

        if (query.Scope is null || !Enum.IsDefined(query.SortKey)
            || query.Scope.Types?.Any(type => !Enum.IsDefined(type)) == true
            || (query.Scope.ImmediateChildrenOnly && query.Scope.RootId != string.Empty
                && string.IsNullOrWhiteSpace(query.Scope.RootId)))
        {
            throw new AdvancedCatalogQueryException("Query scope or sort settings are invalid.");
        }

        if (query.Skip < 0)
        {
            throw new AdvancedCatalogQueryException("Skip must be zero or positive, but was '{0}'.", query.Skip);
        }

        if (query.Take is < 1 or > MaxTake)
        {
            throw new AdvancedCatalogQueryException(
                "Take must be between 1 and '{0}', but was '{1}'.",
                MaxTake,
                query.Take);
        }

        if (!Enum.IsDefined(query.DuplicateFilter))
        {
            throw new AdvancedCatalogQueryException("Duplicate filter mode is invalid.");
        }

        if (!Enum.IsDefined(query.HashAlgorithm))
        {
            throw new AdvancedCatalogQueryException("Hash algorithm is invalid.");
        }

        if (query.DuplicateFilter != DuplicateFilterMode.None && query.HashAlgorithm == ComparisonAlgorithm.None)
        {
            throw new AdvancedCatalogQueryException(
                "A hash algorithm is required when duplicate filtering is enabled.");
        }

        ValidateGroup(query.Root);
    }

    private static void ValidateGroup(CatalogQueryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!Enum.IsDefined(group.Combination) || group.Predicates is null || group.Groups is null)
        {
            throw new AdvancedCatalogQueryException("Query group is invalid.");
        }
        foreach (var predicate in group.Predicates)
        {
            if (predicate is null || !Enum.IsDefined(predicate.Field) || !Enum.IsDefined(predicate.Operator))
            {
                throw new AdvancedCatalogQueryException("Query predicate is invalid.");
            }
            predicate.Validate();
        }

        foreach (var nested in group.Groups)
        {
            ValidateGroup(nested);
        }
    }

    private static bool MatchesGroup(
        CatalogQueryGroup group,
        CatalogDocument document,
        string fullPath,
        IReadOnlyDictionary<string, object?> metadata,
        IReadOnlyDictionary<AdvancedCatalogPredicate, Func<CatalogDocument, bool>> contributed,
        CatalogSearchFieldLookup? quickFindLookup,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hasClauses = group.Predicates.Count > 0 || group.Groups.Count > 0;
        if (!hasClauses)
        {
            return true;
        }

        if (group.Combination == CatalogQueryCombination.All)
        {
            foreach (var predicate in group.Predicates)
            {
                if (!MatchesPredicate(predicate, document, fullPath, metadata, contributed, quickFindLookup))
                {
                    return false;
                }
            }

            foreach (var nested in group.Groups)
            {
                if (!MatchesGroup(nested, document, fullPath, metadata, contributed, quickFindLookup, cancellationToken))
                {
                    return false;
                }
            }

            return true;
        }

        foreach (var predicate in group.Predicates)
        {
            if (MatchesPredicate(predicate, document, fullPath, metadata, contributed, quickFindLookup))
            {
                return true;
            }
        }

        foreach (var nested in group.Groups)
        {
            if (MatchesGroup(nested, document, fullPath, metadata, contributed, quickFindLookup, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesPredicate(
        AdvancedCatalogPredicate predicate,
        CatalogDocument document,
        string fullPath,
        IReadOnlyDictionary<string, object?> metadata,
        IReadOnlyDictionary<AdvancedCatalogPredicate, Func<CatalogDocument, bool>> contributed,
        CatalogSearchFieldLookup? quickFindLookup)
    {
        return predicate.Field switch
        {
            AdvancedCatalogField.Name => MatchText(StoredText(document.Name), predicate),
            AdvancedCatalogField.FullPath => MatchText(fullPath, predicate),
            AdvancedCatalogField.Extension => MatchText(CatalogSearchIndex.NormalizeExtension(document.Name), predicate),
            AdvancedCatalogField.DocumentType => MatchType(document.Type, predicate),
            AdvancedCatalogField.SizeBytes => MatchNumber((decimal)document.Size, document.HasKnownSize, predicate, ParseSizeBytes),
            AdvancedCatalogField.Status => MatchText(StoredText(document.Status), predicate),
            AdvancedCatalogField.CustomProperty => MatchCustomProperty(document, predicate),
            AdvancedCatalogField.Metadata => MatchMetadata(metadata, predicate),
            AdvancedCatalogField.Contributed => MatchContributed(document, predicate, contributed),
            AdvancedCatalogField.QuickFind => predicate.Operator == AdvancedCatalogOperator.Contains
                && predicate.Value is string text && !string.IsNullOrWhiteSpace(text)
                && (CatalogFindService.Matches(fullPath, text)
                    || CatalogFindService.FindMatchingField(document, text, quickFindLookup) is not null),
            _ => false
        };
    }

    private static IReadOnlyDictionary<AdvancedCatalogPredicate, Func<CatalogDocument, bool>> BuildContributedFilters(
        CatalogQueryGroup root, IReadOnlyList<IDetailsColumn>? fields, Func<CatalogDocument, CatalogItem> projectItem)
    {
        var columns = (fields ?? []).DistinctBy(field => field.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
        var filters = new Dictionary<AdvancedCatalogPredicate, Func<CatalogDocument, bool>>();
        AddGroup(root);
        return filters;

        void AddGroup(CatalogQueryGroup group)
        {
            foreach (var predicate in group.Predicates.Where(predicate => predicate.Field == AdvancedCatalogField.Contributed))
            {
                if (filters.ContainsKey(predicate))
                {
                    continue;
                }

                if (!columns.TryGetValue(predicate.Key!, out var field))
                {
                    filters[predicate] = _ => predicate.Operator == AdvancedCatalogOperator.IsMissing;
                    continue;
                }

                var comparison = predicate.Operator == AdvancedCatalogOperator.OneOf
                    ? CatalogComparisonMethod.Equals
                    : Enum.Parse<CatalogComparisonMethod>(predicate.Operator.ToString());
                var terms = predicate.Operator == AdvancedCatalogOperator.OneOf
                    ? predicate.Values!.OfType<string>()
                    : new[] { Convert.ToString(predicate.Value, CultureInfo.InvariantCulture) ?? string.Empty };
                var compiled = new List<Func<CatalogItem, bool>>();
                foreach (var term in terms)
                {
                    try
                    {
                        compiled.Add(field.BuildFilter(comparison, term).Compile());
                    }
                    catch (UnsupportedCatalogComparisonException)
                    {
                        // A saved query can reference a comparison that the column no longer supports.
                    }
                }

                filters[predicate] = document =>
                {
                    if (compiled.Count == 0)
                    {
                        return false;
                    }

                    var item = projectItem(document);
                    return compiled.Any(filter => filter(item));
                };
            }

            foreach (var nested in group.Groups)
            {
                AddGroup(nested);
            }
        }
    }

    private static bool MatchContributed(
        CatalogDocument document,
        AdvancedCatalogPredicate predicate,
        IReadOnlyDictionary<AdvancedCatalogPredicate, Func<CatalogDocument, bool>> contributed) =>
        contributed[predicate](document);

    private static bool MatchCustomProperty(CatalogDocument document, AdvancedCatalogPredicate predicate)
    {
        // A missing key and an empty (or all-missing) value are equivalent here:
        // persistence layers may drop empty collections, so both count as missing
        // and both satisfy NotEquals.
        if (!document.Properties.TryGetValue(predicate.Key!, out var raw) || IsMissingValue(raw))
        {
            return predicate.Operator is AdvancedCatalogOperator.IsMissing or AdvancedCatalogOperator.NotEquals;
        }

        return MatchStoredValue(raw, unit: null, predicate);
    }

    private static bool MatchMetadata(IReadOnlyDictionary<string, object?> metadata, AdvancedCatalogPredicate predicate)
    {
        object? raw = null;
        var found = false;
        foreach (var pair in metadata)
        {
            if (string.Equals(pair.Key, predicate.Key, StringComparison.OrdinalIgnoreCase))
            {
                raw = pair.Value;
                found = true;
                break;
            }
        }

        if (!found)
        {
            return predicate.Operator == AdvancedCatalogOperator.IsMissing;
        }

        return MatchStoredValue(raw, unit: ExtractUnit(raw), predicate);
    }

    private static bool MatchStoredValue(object? raw, string? unit, AdvancedCatalogPredicate predicate)
    {
        if (raw is System.Collections.IEnumerable sequence && raw is not string)
        {
            return MatchSequence(sequence, unit, predicate);
        }

        if (IsMissingValue(raw))
        {
            return predicate.Operator == AdvancedCatalogOperator.IsMissing;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsMissing)
        {
            return false;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsPresent)
        {
            return true;
        }

        // Custom property text retains its literal spelling for text and equality operators.
        // Explicit ordering operators still support numeric and date values stored as strings.
        if (predicate.Field == AdvancedCatalogField.CustomProperty && raw is string text &&
            predicate.Operator is AdvancedCatalogOperator.Contains or AdvancedCatalogOperator.Equals
                or AdvancedCatalogOperator.NotEquals or AdvancedCatalogOperator.StartsWith
                or AdvancedCatalogOperator.EndsWith or AdvancedCatalogOperator.OneOf)
        {
            return MatchText(text, predicate);
        }

        if (TryGetInstant(raw, out var instant))
        {
            return MatchInstant(instant, unit, predicate);
        }

        if (TryGetNumber(raw, out var number))
        {
            return MatchNumber(number, hasValue: true, predicate, value => GetComparisonNumber(value, unit));
        }

        return MatchText(Convert.ToString(raw, CultureInfo.InvariantCulture), predicate);
    }

    /// <summary>
    /// Matches multi-value properties (such as the tag id list): an empty or
    /// all-missing sequence counts as missing, and also as not equal to any
    /// value. Otherwise any present item may satisfy the predicate, while
    /// NotEquals holds when no present item is equal.
    /// </summary>
    private static bool MatchSequence(System.Collections.IEnumerable sequence, string? unit, AdvancedCatalogPredicate predicate)
    {
        var items = new List<object?>();
        foreach (var item in sequence)
        {
            items.Add(item);
        }

        if (items.All(IsMissingValue))
        {
            return predicate.Operator is AdvancedCatalogOperator.IsMissing or AdvancedCatalogOperator.NotEquals;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsMissing)
        {
            return false;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsPresent)
        {
            return true;
        }

        if (predicate.Operator == AdvancedCatalogOperator.NotEquals)
        {
            return !items.Any(item => !IsMissingValue(item) &&
                MatchStoredValue(item, ExtractUnit(item) ?? unit, predicate with { Operator = AdvancedCatalogOperator.Equals }));
        }

        return items.Any(item => !IsMissingValue(item) &&
            MatchStoredValue(item, ExtractUnit(item) ?? unit, predicate));
    }

    private static bool MatchType(CatalogDocumentType type, AdvancedCatalogPredicate predicate)
    {
        var stored = type.ToString();
        return predicate.Operator switch
        {
            AdvancedCatalogOperator.IsMissing => false,
            AdvancedCatalogOperator.IsPresent => true,
            _ => MatchText(stored, predicate)
        };
    }

    private static bool MatchText(string? stored, AdvancedCatalogPredicate predicate)
    {
        if (IsMissingValue(stored))
        {
            return predicate.Operator == AdvancedCatalogOperator.IsMissing;
        }

        var value = stored ?? string.Empty;
        switch (predicate.Operator)
        {
            case AdvancedCatalogOperator.IsMissing:
                return false;
            case AdvancedCatalogOperator.IsPresent:
                return true;
            case AdvancedCatalogOperator.Contains:
                return predicate.Value is string text && value.Contains(text, StringComparison.OrdinalIgnoreCase);
            case AdvancedCatalogOperator.Equals:
                return predicate.Value is string equals &&
                    string.Equals(value, equals, StringComparison.OrdinalIgnoreCase);
            case AdvancedCatalogOperator.NotEquals:
                return predicate.Value is string notEquals &&
                    !string.Equals(value, notEquals, StringComparison.OrdinalIgnoreCase);
            case AdvancedCatalogOperator.StartsWith:
                return predicate.Value is string prefix && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            case AdvancedCatalogOperator.EndsWith:
                return predicate.Value is string suffix && value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
            case AdvancedCatalogOperator.OneOf:
                return predicate.Values is not null &&
                    predicate.Values.OfType<string>().Any(option =>
                        string.Equals(value, option, StringComparison.OrdinalIgnoreCase));
            case AdvancedCatalogOperator.GreaterThan:
            case AdvancedCatalogOperator.GreaterThanOrEqual:
            case AdvancedCatalogOperator.LessThan:
            case AdvancedCatalogOperator.LessThanOrEqual:
                if (TryGetNumber(value, out var left) && TryGetNumber(predicate.Value, out var right))
                {
                    return CompareNumbers(left, right, predicate.Operator);
                }

                return false;
            default:
                return false;
        }
    }

    private static bool MatchNumber<T>(T stored, bool hasValue, AdvancedCatalogPredicate predicate,
        Func<object?, T?> normalize) where T : struct, INumber<T>
    {
        if (!hasValue)
        {
            return predicate.Operator == AdvancedCatalogOperator.IsMissing;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsMissing)
        {
            return false;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsPresent)
        {
            return true;
        }

        if (predicate.Operator == AdvancedCatalogOperator.OneOf)
        {
            return predicate.Values is not null &&
                predicate.Values.Any(option => normalize(option) is { } candidate &&
                    stored.Equals(candidate));
        }

        // Substring operators compare the stored number's invariant text with the needle as typed,
        // so a fragment such as "." or "2." must not need to parse as a number on its own.
        if (predicate.Operator is AdvancedCatalogOperator.Contains
            or AdvancedCatalogOperator.StartsWith or AdvancedCatalogOperator.EndsWith)
        {
            var text = stored.ToString(null, CultureInfo.InvariantCulture);
            var needle = Convert.ToString(predicate.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            return predicate.Operator switch
            {
                AdvancedCatalogOperator.Contains => text.Contains(needle, StringComparison.OrdinalIgnoreCase),
                AdvancedCatalogOperator.StartsWith => text.StartsWith(needle, StringComparison.OrdinalIgnoreCase),
                _ => text.EndsWith(needle, StringComparison.OrdinalIgnoreCase)
            };
        }

        var normalized = normalize(predicate.Value);
        if (normalized is null)
        {
            return false;
        }

        return predicate.Operator switch
        {
            AdvancedCatalogOperator.Equals => stored.Equals(normalized.Value),
            AdvancedCatalogOperator.NotEquals => !stored.Equals(normalized.Value),
            AdvancedCatalogOperator.GreaterThan => stored > normalized.Value,
            AdvancedCatalogOperator.GreaterThanOrEqual => stored >= normalized.Value,
            AdvancedCatalogOperator.LessThan => stored < normalized.Value,
            AdvancedCatalogOperator.LessThanOrEqual => stored <= normalized.Value,
            _ => false
        };
    }

    private static double? GetComparisonNumber(object? raw, string? unit) =>
        TryGetNumber(raw, out var number) ? ConvertUnits(number, ExtractUnit(raw), unit) : null;

    internal static decimal? ParseSizeBytes(object? raw)
    {
        var text = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
        if (ParseScaledSize(text, 1) is { } bytes)
        {
            return bytes;
        }

        var unitStart = text.Length;
        while (unitStart > 0 && char.IsAsciiLetter(text[unitStart - 1]))
        {
            unitStart--;
        }

        return unitStart < text.Length && TryByteScale(text[unitStart..]) is { } scale
            ? ParseScaledSize(text[..unitStart], scale)
            : null;
    }

    private static decimal? ParseScaledSize(string text, long scale)
    {
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number != 0)
        {
            try
            {
                return number * scale;
            }
            catch (OverflowException)
            {
                // Check the wider floating-point range below.
            }
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var approximate))
        {
            return null;
        }

        // Values outside decimal's range still compare unambiguously to any Int64 size.
        var bytes = approximate * scale;
        if (!double.IsFinite(bytes))
        {
            return null;
        }

        if (bytes == 0)
        {
            return 0;
        }

        if (number == 0 && Math.Abs(bytes) < 1)
        {
            // Preserve the ordering of a nonzero threshold that rounds to zero in decimal.
            return bytes > 0 ? 0.0000000000000000000000000001m : -0.0000000000000000000000000001m;
        }

        return bytes > 0 ? decimal.MaxValue : decimal.MinValue;
    }

    private static bool MatchInstant(DateTimeOffset instant, string? unit, AdvancedCatalogPredicate predicate)
    {
        if (!string.IsNullOrWhiteSpace(unit))
        {
            return false;
        }

        if (predicate.Operator == AdvancedCatalogOperator.IsPresent)
        {
            return true;
        }

        if (predicate.Operator == AdvancedCatalogOperator.OneOf)
        {
            return predicate.Values is not null &&
                predicate.Values.Any(option => TryGetInstant(option, out var candidate) &&
                    instant.UtcDateTime.Equals(candidate.UtcDateTime));
        }

        if (!TryGetInstant(predicate.Value, out var comparison))
        {
            return predicate.Operator == AdvancedCatalogOperator.NotEquals && predicate.Value is string;
        }

        var left = instant.UtcDateTime;
        var right = comparison.UtcDateTime;
        return predicate.Operator switch
        {
            AdvancedCatalogOperator.Equals => left.Equals(right),
            AdvancedCatalogOperator.NotEquals => !left.Equals(right),
            AdvancedCatalogOperator.GreaterThan => left > right,
            AdvancedCatalogOperator.GreaterThanOrEqual => left >= right,
            AdvancedCatalogOperator.LessThan => left < right,
            AdvancedCatalogOperator.LessThanOrEqual => left <= right,
            _ => false
        };
    }

    private static bool CompareNumbers(double left, double right, AdvancedCatalogOperator op) => op switch
    {
        AdvancedCatalogOperator.GreaterThan => left > right,
        AdvancedCatalogOperator.GreaterThanOrEqual => left >= right,
        AdvancedCatalogOperator.LessThan => left < right,
        AdvancedCatalogOperator.LessThanOrEqual => left <= right,
        AdvancedCatalogOperator.Equals => left.Equals(right),
        AdvancedCatalogOperator.NotEquals => !left.Equals(right),
        _ => false
    };

    private static bool IsMissingValue(object? raw) => raw is null ||
        (raw is string text && string.IsNullOrWhiteSpace(text));

    private static string? StoredText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool TryGetNumber(object? raw, out double number)
    {
        switch (raw)
        {
            case null:
                number = 0;
                return false;
            case double d when double.IsFinite(d):
                number = d;
                return true;
            case float f when float.IsFinite(f):
                number = f;
                return true;
            case long l:
                number = l;
                return true;
            case int i:
                number = i;
                return true;
            case bool:
                number = 0;
                return false;
            case DateTime:
            case DateTimeOffset:
                number = 0;
                return false;
            default:
                return double.TryParse(
                    Convert.ToString(raw, CultureInfo.InvariantCulture),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out number);
        }
    }

    private static bool TryGetInstant(object? raw, out DateTimeOffset instant)
    {
        switch (raw)
        {
            case DateTimeOffset offset:
                instant = offset;
                return true;
            case DateTime dateTime:
                instant = new DateTimeOffset(DateTime.SpecifyKind(dateTime, DateTimeKind.Utc));
                return true;
            case string text when DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed):
                instant = parsed;
                return true;
            default:
                instant = default;
                return false;
        }
    }

    private static string? ExtractUnit(object? raw)
    {
        var text = raw as string;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? parts[1] : null;
    }

    private static double? ConvertUnits(double value, string? fromUnit, string? toUnit)
    {
        if (string.Equals(fromUnit, toUnit, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        if (TryByteScale(fromUnit) is { } from && TryByteScale(toUnit) is { } to)
        {
            return value * from / to;
        }

        return null;
    }

    private static long? TryByteScale(string? unit) => unit?.Trim().ToUpperInvariant() switch
    {
        null or "" or "B" => 1,
        "KB" => (long)1.Kilobytes().Bytes,
        "MB" => (long)1.Megabytes().Bytes,
        "GB" => (long)1.Gigabytes().Bytes,
        "TB" => (long)1.Terabytes().Bytes,
        _ => null
    };

    /// <summary>
    /// Classifies file entries with known sizes by (size, normalized hash) across the full scope, then
    /// filters to duplicates (groups of 2+) or uniques (singletons). Classification is
    /// performed on all file entries before any predicate filtering, so a name filter
    /// cannot hide the other member of a duplicate group.
    /// </summary>
    private static IReadOnlyList<CatalogDocument> ClassifyByDuplicateStatus(
        CatalogSearchIndex index,
        IReadOnlyList<CatalogDocument> candidates,
        AdvancedCatalogQuery query,
        MetadataLookup? metadataLookup,
        CancellationToken cancellationToken)
    {
        var groups = new Dictionary<(long Size, string Hash), List<CatalogDocument>>(
            EqualityComparer<(long, string)>.Default);

        foreach (var document in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (document.Type != CatalogDocumentType.File || !document.HasKnownSize)
            {
                continue;
            }

            var hash = TryNormalizeHash(document, query.HashAlgorithm, metadataLookup);
            if (hash is null)
            {
                continue;
            }

            var key = (document.Size, hash);
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
            }

            list.Add(document);
        }

        var resultIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups.Values)
        {
            if (query.DuplicateFilter == DuplicateFilterMode.Duplicates && group.Count >= 2)
            {
                foreach (var doc in group)
                {
                    resultIds.Add(doc.Id);
                }
            }
            else if (query.DuplicateFilter == DuplicateFilterMode.Uniques && group.Count == 1)
            {
                resultIds.Add(group[0].Id);
            }
        }

        return candidates.Where(doc => resultIds.Contains(doc.Id)).ToArray();
    }

    /// <summary>
    /// Attempts to extract and normalize a hash value for the given document using the
    /// specified algorithm. Returns null if the hash is missing, invalid, or ambiguous.
    /// </summary>
    private static string? TryNormalizeHash(
        CatalogDocument document,
        ComparisonAlgorithm algorithm,
        MetadataLookup? metadataLookup)
    {
        return algorithm switch
        {
            ComparisonAlgorithm.Sha256 => TryNormalizeSha256(document, metadataLookup),
            ComparisonAlgorithm.Crc32 => TryNormalizeCrc32(document, metadataLookup),
            _ => null
        };
    }

    private static string? TryNormalizeSha256(
        CatalogDocument document,
        MetadataLookup? metadataLookup)
    {
        var raw = LookupHashValue(document, "sha256", metadataLookup);
        if (raw is not string text)
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.Length != 64)
        {
            return null;
        }

        foreach (var c in trimmed)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }

        return trimmed.ToLowerInvariant();
    }

    private static string? TryNormalizeCrc32(
        CatalogDocument document,
        MetadataLookup? metadataLookup)
    {
        var raw = LookupHashValue(document, "crc32", metadataLookup);
        if (raw is null)
        {
            return null;
        }

        if (raw is uint u)
        {
            return u.ToString("x8", CultureInfo.InvariantCulture);
        }

        if (raw is int or long)
        {
            var num = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            return num is >= 0 and <= uint.MaxValue
                ? ((uint)num).ToString("x8", CultureInfo.InvariantCulture)
                : null;
        }

        if (raw is not string text)
        {
            return null;
        }

        var trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        // Handle "0x" prefixed hex.
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 2)
        {
            var hexPart = trimmed[2..];
            if (hexPart.Length <= 8
                && uint.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hexVal))
            {
                return hexVal.ToString("x8", CultureInfo.InvariantCulture);
            }

            return null;
        }

        // Exactly 8 hex chars: hex if contains a-f, ambiguous if all digits.
        if (trimmed.Length == 8 && IsAllHexDigits(trimmed))
        {
            if (ContainsAlphaHexDigit(trimmed))
            {
                return trimmed.ToLowerInvariant();
            }

            // All digits 0-9, exactly 8 chars → ambiguous → exclude.
            return null;
        }

        // All digits, not 8 chars → decimal.
        if (IsAllDigits(trimmed) && trimmed.Length != 8
            && uint.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var decimalVal))
        {
            return decimalVal.ToString("x8", CultureInfo.InvariantCulture);
        }

        return null;
    }

    /// <summary>
    /// Looks up a hash value from metadata (plugin-provided) or catalog properties.
    /// Uses case-insensitive key matching for property lookups.
    /// </summary>
    private static object? LookupHashValue(
        CatalogDocument document,
        string key,
        MetadataLookup? metadataLookup)
    {
        if (metadataLookup is not null)
        {
            var metadata = metadataLookup(document);
            if (metadata is not null && TryGetValueIgnoreCase(metadata, key, out var metaVal) && metaVal is not null)
            {
                return metaVal;
            }
        }

        if (TryGetValueIgnoreCase(document.Properties, key, out var propVal))
        {
            return propVal;
        }

        return null;
    }

    private static bool TryGetValueIgnoreCase(
        IReadOnlyDictionary<string, object?> dict,
        string key,
        out object? value)
    {
        foreach (var kvp in dict)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kvp.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool IsAllHexDigits(string text)
    {
        foreach (var c in text)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAlphaHexDigit(string text)
    {
        foreach (var c in text)
        {
            if ((c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAllDigits(string text)
    {
        foreach (var c in text)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }
}
