using System;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Parameters = Couchbase.Lite.Query.Parameters;
using SkyCD.Core.Storage.Exceptions;
using SkyCD.Documents;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.Plugin.Runtime.Storage;

namespace SkyCD.Core.Storage;

internal sealed class PluginTableQueryTranslation(Type recordType)
{
    private static readonly JsonSerializerOptions SerializerOptions = PluginModelSerializer.Options;
    private int parameterCount;

    public Parameters Parameters { get; } = new();

    public string TranslateFilter(LambdaExpression predicate)
    {
        if (predicate.Parameters.Count != 1 || predicate.Parameters[0].Type != recordType)
        {
            throw new UnsupportedPluginQueryException("this filter signature");
        }

        return TranslateCondition(predicate.Body, predicate.Parameters[0]);
    }

    public string TranslateSort(LambdaExpression selector)
    {
        if (selector.Parameters.Count != 1 || selector.Parameters[0].Type != recordType)
        {
            throw new UnsupportedPluginQueryException("this sort expression");
        }

        return ReadField(selector.Body, selector.Parameters[0])
               ?? throw new UnsupportedPluginQueryException("this sort expression");
    }

    private string TranslateCondition(Expression expression, ParameterExpression record)
    {
        if (expression is UnaryExpression { NodeType: ExpressionType.Not } negation)
        {
            return $"(NOT {TranslateCondition(negation.Operand, record)})";
        }

        if (expression is UnaryExpression { NodeType: ExpressionType.Convert, Operand: var converted }
            && converted.Type == typeof(bool))
        {
            return TranslateCondition(converted, record);
        }

        if (expression is MemberExpression { Member.Name: nameof(Nullable<int>.HasValue) } hasValue
            && hasValue.Expression is not null && ReadField(hasValue.Expression, record) is { } nullableField)
        {
            return $"(IFMISSINGORNULL({nullableField}, NULL) IS NOT NULL)";
        }

        if (expression is MemberExpression memberExpression && ReadField(memberExpression, record) is { } boolField)
        {
            return $"IFMISSINGORNULL({boolField} = TRUE, FALSE)";
        }

        if (expression is BinaryExpression binary)
        {
            return binary.NodeType switch
            {
                ExpressionType.AndAlso =>
                    $"({TranslateCondition(binary.Left, record)} AND {TranslateCondition(binary.Right, record)})",
                ExpressionType.OrElse =>
                    $"({TranslateCondition(binary.Left, record)} OR {TranslateCondition(binary.Right, record)})",
                ExpressionType.Equal => CompareEquality(binary, record),
                ExpressionType.NotEqual => $"(NOT {CompareEquality(binary, record)})",
                ExpressionType.GreaterThan => CompareOrdered(binary, record, ">", "<"),
                ExpressionType.GreaterThanOrEqual => CompareOrdered(binary, record, ">=", "<="),
                ExpressionType.LessThan => CompareOrdered(binary, record, "<", ">"),
                ExpressionType.LessThanOrEqual => CompareOrdered(binary, record, "<=", ">="),
                _ => throw new UnsupportedPluginQueryException("this predicate operator")
            };
        }

        throw new UnsupportedPluginQueryException("this predicate");
    }

    private string CompareEquality(BinaryExpression comparison, ParameterExpression record)
    {
        var enumComparison = CompareEnumEquality(comparison.Left, comparison.Right, record)
            ?? CompareEnumEquality(comparison.Right, comparison.Left, record);
        if (enumComparison is not null) return enumComparison;

        if (ReadField(comparison.Left, record) is { } leftField)
        {
            return CompareFieldWithValue(leftField, ReadValue(comparison.Right), record);
        }

        if (ReadField(comparison.Right, record) is { } rightField)
        {
            return CompareFieldWithValue(rightField, ReadValue(comparison.Left), record);
        }

        if (ReadField(comparison.Left, record) is null && ReadField(comparison.Right, record) is null)
        {
            throw new UnsupportedPluginQueryException("this predicate");
        }

        throw new UnsupportedPluginQueryException("this predicate");
    }

    private string? CompareEnumEquality(Expression field, Expression value, ParameterExpression record)
    {
        if (field is not UnaryExpression { NodeType: ExpressionType.Convert, Operand: MemberExpression member } conversion ||
            !member.Type.IsEnum || conversion.Type != Enum.GetUnderlyingType(member.Type) ||
            ReadField(member, record) is not { } sql || ReadValue(value) is not { } constant)
        {
            return null;
        }

        return CompareFieldWithValue(sql, Enum.ToObject(member.Type, constant), record);
    }

    private string CompareFieldWithValue(string field, object? value, ParameterExpression record)
    {
        if (value is null)
        {
            return $"(IFMISSINGORNULL({field}, NULL) IS NULL)";
        }

        var parameter = Bind(value);
        if (record.Type == typeof(IActionLogItem) && value is Type modelType &&
            modelType.Assembly == typeof(ActionLogItem).Assembly && modelType.FullName is { } name)
        {
            // Action log records retain the assembly identity used when they were written.
            var historicalIdentity = Bind($"^{Regex.Escape(name)}, (SkyCD[.]Core|SkyCD[.]Documents)(,|$)");
            return $"IFMISSINGORNULL(({field} = {parameter} OR REGEXP_CONTAINS({field}, {historicalIdentity})), FALSE)";
        }

        return $"IFMISSINGORNULL({field} = {parameter}, FALSE)";
    }

    private string CompareOrdered(BinaryExpression comparison, ParameterExpression record, string operation,
        string reversedOperation)
    {
        if (ReadField(comparison.Left, record) is { } leftField)
        {
            var value = ReadValue(comparison.Right);
            if (value is null)
            {
                throw new UnsupportedPluginQueryException("comparing against null");
            }

            return $"IFMISSINGORNULL({leftField} {operation} {Bind(value)}, FALSE)";
        }

        if (ReadField(comparison.Right, record) is { } rightField)
        {
            var value = ReadValue(comparison.Left);
            if (value is null)
            {
                throw new UnsupportedPluginQueryException("comparing against null");
            }

            return $"IFMISSINGORNULL({rightField} {reversedOperation} {Bind(value)}, FALSE)";
        }

        throw new UnsupportedPluginQueryException("this predicate");
    }

    private string? ReadField(Expression expression, ParameterExpression record)
    {
        while (true)
        {
            if (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } conversion)
            {
                var targetType = Nullable.GetUnderlyingType(conversion.Type) ?? conversion.Type;
                var operandType = Nullable.GetUnderlyingType(conversion.Operand.Type) ?? conversion.Operand.Type;
                if (targetType == operandType)
                {
                    expression = conversion.Operand;
                    continue;
                }

                if (conversion.Type == typeof(int) && operandType.IsEnum)
                {
                    throw new UnsupportedPluginQueryException("comparing an enum cast to a number");
                }

                if (targetType == operandType)
                {
                    expression = conversion.Operand;
                    continue;
                }

                if (conversion.Type == typeof(bool) && operandType == typeof(bool))
                {
                    expression = conversion.Operand;
                    continue;
                }

                return null;
            }

            if (expression is MemberExpression { Member.Name: nameof(Nullable<int>.Value) } valueMember
                && valueMember.Expression is not null)
            {
                expression = valueMember.Expression;
                continue;
            }

            break;
        }

        if (expression is not MemberExpression member || member.Expression != record
            || member.Member is not PropertyInfo property || !IsSupportedScalar(property.PropertyType))
        {
            return null;
        }

        return FieldSql(property);
    }

    private static string FieldSql(PropertyInfo property)
    {
        var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
            ?? SerializerOptions.PropertyNamingPolicy?.ConvertName(property.Name)
            ?? property.Name;
        var camel = QuoteIdentifier(jsonName);
        if (string.Equals(jsonName, property.Name, StringComparison.Ordinal))
        {
            return $"doc.{camel}";
        }

        return $"IFMISSINGORNULL(doc.{camel}, doc.{QuoteIdentifier(property.Name)})";
    }

    private static bool IsSupportedScalar(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum || type == typeof(string) || type == typeof(bool)
            || type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
            || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte)
            || type == typeof(double) || type == typeof(float) || type == typeof(decimal)
            || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(Type);
    }

    internal static object? ReadValue(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } conversion)
        {
            expression = conversion.Operand;
        }

        return expression switch
        {
            ConstantExpression constant => constant.Value,
            MemberExpression { Member: FieldInfo { IsStatic: false } field, Expression: { } owner } =>
                field.GetValue(ReadValue(owner)),
            MemberExpression { Member: PropertyInfo { GetMethod.IsStatic: false } property, Expression: { } owner } =>
                property.GetValue(ReadValue(owner)),
            MemberExpression { Member: FieldInfo { IsStatic: true } field } => field.GetValue(null),
            MemberExpression { Member: PropertyInfo { GetMethod.IsStatic: true } property } => property.GetValue(null),
            _ => throw new UnsupportedPluginQueryException("this comparison value")
        };
    }

    private static object? ReadConstantValue(Expression expression) => ReadValue(expression);

    private string Bind(object value)
    {
        if (value is Enum enumeration)
        {
            value = enumeration.ToString();
        }
        else if (value is Type modelType)
        {
            value = modelType.AssemblyQualifiedName ?? throw new UnsupportedPluginQueryException("a model type without an assembly identity");
        }
        else if (value is Guid guid)
        {
            value = guid.ToString();
        }
        else if (value is DateTime or DateTimeOffset)
        {
            value = JsonSerializer.Serialize(value, value.GetType(), SerializerOptions).Trim('"');
        }
        else if (value is byte or sbyte or short or ushort or uint or ulong)
        {
            value = Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        else if (value is float)
        {
            value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        else if (value is decimal)
        {
            value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        if (value is not (string or bool or int or long or double))
        {
            throw new UnsupportedPluginQueryException("this comparison value type");
        }

        var name = $"value{parameterCount++}";
        Parameters.SetValue(name, value);
        return "$" + name;
    }

    private static string QuoteIdentifier(string value) => "`" + value.Replace("`", "``", StringComparison.Ordinal) + "`";
}
