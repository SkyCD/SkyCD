using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Parameters = Couchbase.Lite.Query.Parameters;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogQueryTranslation(Func<string, string> validateTextProperty, bool originalParents)
{
    private int parameterCount;

    public Parameters Parameters { get; } = new();

    public string TranslateFilter(Expression<Func<CatalogRecord, bool>> predicate) =>
        TranslateCondition(predicate.Body, predicate.Parameters[0]);

    public string TranslateSort(LambdaExpression selector) =>
        ReadField(selector.Body, selector.Parameters[0]) ??
        throw new UnsupportedCatalogQueryException("this sort expression");

    private string TranslateCondition(Expression expression, ParameterExpression record)
    {
        if (expression is UnaryExpression { NodeType: ExpressionType.Not } negation)
        {
            return $"(NOT {TranslateCondition(negation.Operand, record)})";
        }

        if (expression is MethodCallExpression
            {
                Method.Name: "ContainsKey",
                Object: MemberExpression { Member.Name: nameof(CatalogRecord.Properties) } member,
                Arguments.Count: 1
            } call && member.Expression == record && ReadValue(call.Arguments[0]) is string name)
        {
            var key = validateTextProperty(name);
            var field = $"doc.{nameof(CatalogDocument.Properties)}.`{key}`";
            var protectedPattern = Bind(CatalogPropertyProtection.EnvelopePrefix + "%");
            return $"({field} IS NOT MISSING AND NOT (ISSTRING({field}) AND {field} LIKE {protectedPattern}))";
        }

        if (expression is not BinaryExpression binary)
        {
            throw new UnsupportedCatalogQueryException("this predicate");
        }

        return binary.NodeType switch
        {
            ExpressionType.AndAlso =>
                $"({TranslateCondition(binary.Left, record)} AND {TranslateCondition(binary.Right, record)})",
            ExpressionType.OrElse =>
                $"({TranslateCondition(binary.Left, record)} OR {TranslateCondition(binary.Right, record)})",
            ExpressionType.Equal => CompareEquality(binary, record),
            ExpressionType.NotEqual => $"(NOT {CompareEquality(binary, record)})",
            ExpressionType.GreaterThan => Compare(binary, record, ">"),
            ExpressionType.GreaterThanOrEqual => Compare(binary, record, ">="),
            ExpressionType.LessThan => Compare(binary, record, "<"),
            ExpressionType.LessThanOrEqual => Compare(binary, record, "<="),
            _ => throw new UnsupportedCatalogQueryException("this predicate operator")
        };
    }

    private string CompareEquality(BinaryExpression comparison, ParameterExpression record)
    {
        var left = ReadOperand(comparison.Left, record);
        var right = ReadOperand(comparison.Right, record);
        if (right == "NULL" || left == "NULL")
        {
            return $"({(right == "NULL" ? left : right)} IS NULL)";
        }

        return $"(IFMISSINGORNULL({left} = {right}, FALSE) OR ({left} IS NULL AND {right} IS NULL))";
    }

    private string Compare(BinaryExpression comparison, ParameterExpression record, string operation) =>
        $"({ReadOperand(comparison.Left, record)} {operation} {ReadOperand(comparison.Right, record)})";

    private string ReadOperand(Expression expression, ParameterExpression record)
    {
        if (expression is UnaryExpression { NodeType: ExpressionType.Convert, Type: var target, Operand: var operand }
            && (target == typeof(long) && operand.Type == typeof(int) || operand.Type.IsEnum && target == typeof(int)))
        {
            expression = operand;
        }

        if (expression is UnaryExpression { NodeType: ExpressionType.Convert, Type: var type, Operand: var property }
            && type == typeof(string) && ReadTextProperty(property, record) is { } name)
        {
            var key = validateTextProperty(name);
            var field = $"doc.{nameof(CatalogDocument.Properties)}.`{key}`";
            var protectedPattern = Bind(CatalogPropertyProtection.EnvelopePrefix + "%");
            return $"(CASE WHEN ISSTRING({field}) AND NOT ({field} LIKE {protectedPattern}) THEN {field} ELSE NULL END)";
        }

        return ReadField(expression, record) ?? Bind(ReadValue(expression));
    }

    internal static string? ReadTextProperty(Expression expression, ParameterExpression record)
    {
        if (expression is MethodCallExpression
            {
                Method.Name: "get_Item",
                Object: MemberExpression { Member.Name: nameof(CatalogRecord.Properties) } member,
                Arguments.Count: 1
            } call && member.Expression == record && ReadValue(call.Arguments[0]) is string name)
        {
            return name;
        }

        return null;
    }

    private string? ReadField(Expression expression, ParameterExpression record)
    {
        if (expression is not MemberExpression member || member.Expression != record)
        {
            return null;
        }

        return member.Member.Name switch
        {
            nameof(CatalogRecord.Id) => $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.Id)}, '')",
            nameof(CatalogRecord.Kind) => ReadEnumField<CatalogRecordKind>(nameof(CatalogDocument.Type), CatalogRecordKind.File),
            nameof(CatalogRecord.ContentsState) => ReadEnumField<CatalogRecordContentsState>(nameof(CatalogDocument.ContentsState), CatalogRecordContentsState.Known),
            nameof(CatalogRecord.Name) => $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.Name)}, '')",
            nameof(CatalogRecord.ParentId) => originalParents
                ? $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.OriginalParentId)}, doc.{nameof(CatalogDocument.ParentId)}, NULL)"
                : $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.ParentId)}, NULL)",
            nameof(CatalogRecord.Status) => $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.Status)}, NULL)",
            nameof(CatalogRecord.Size) => $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.Size)}, 0)",
            nameof(CatalogRecord.ChildrenCount) => $"IFMISSINGORNULL(doc.{nameof(CatalogDocument.ChildrenCount)}, 0)",
            _ => throw new UnsupportedCatalogQueryException($"the field '{member.Member.Name}'")
        };
    }

    private static string ReadEnumField<T>(string field, T defaultValue) where T : struct, Enum
    {
        var branches = string.Join(" ", Enum.GetValues<T>().Select(value =>
            $"WHEN '{value}' THEN {Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)}"));
        return $"(CASE doc.{field} {branches} ELSE {Convert.ToInt32(defaultValue, System.Globalization.CultureInfo.InvariantCulture)} END)";
    }

    private static object? ReadValue(Expression expression) => expression switch
    {
        ConstantExpression constant => constant.Value,
        MemberExpression { Member: FieldInfo { IsStatic: false } field, Expression: { } owner } =>
            field.GetValue(ReadValue(owner)),
        _ => throw new UnsupportedCatalogQueryException("this comparison value")
    };

    private string Bind(object? value)
    {
        if (value is null)
        {
            return "NULL";
        }

        if (value is Enum enumeration) value = Convert.ToInt32(enumeration, System.Globalization.CultureInfo.InvariantCulture);
        if (value is not (string or int or long))
        {
            throw new UnsupportedCatalogQueryException("this comparison value type");
        }

        var name = $"value{parameterCount++}";
        Parameters.SetValue(name, value);
        return "$" + name;
    }
}
