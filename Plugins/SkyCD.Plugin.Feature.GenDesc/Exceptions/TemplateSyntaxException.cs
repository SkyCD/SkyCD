using System;

namespace SkyCD.Plugin.Feature.GenDesc.Exceptions;

/// <summary>Raised when a template body contains syntax the engine cannot compile.</summary>
public sealed class TemplateSyntaxException : Exception
{
    public TemplateSyntaxException(string message)
        : base($"Template syntax error: {message}")
    {
        Detail = message;
    }

    public TemplateSyntaxException(string message, int line)
        : base($"Template syntax error at line {line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {message}")
    {
        Detail = message;
        Line = line;
    }

    internal TemplateSyntaxException(string detail, string key, params object[] arguments)
        : this(detail)
    {
        Translation = new TemplateFailureTranslation(key, arguments);
    }

    internal TemplateFailureTranslation? Translation { get; }

    public string Detail { get; }

    public int? Line { get; }
}
