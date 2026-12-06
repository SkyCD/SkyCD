using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;

namespace SkyCD.UI.Localization;

/// <summary>Explicit-source binding independent of a view's compiled data context.</summary>
public sealed class TranslateExtension(string key) : MarkupExtension
{
    private static readonly FuncValueConverter<string, string> StripMnemonicConverter = new(MnemonicText.Strip);

    public bool StripMnemonic { get; set; }

    /// <summary>Translation namespace (i18next domain) for a short key.</summary>
    public string? Namespace { get; set; }

    public override object ProvideValue(System.IServiceProvider serviceProvider)
    {
        var binding = CreateBinding(Namespace is null ? key : Namespace + "." + key);
        if (StripMnemonic)
        {
            binding.Converter = StripMnemonicConverter;
        }

        return binding;
    }

    public static Binding CreateBinding(string key) =>
        new($"[{key}]")
        {
            Source = LocalizationService.Current,
            Mode = BindingMode.OneWay
        };

    /// <summary>Creates a binding for a short key in the given translation namespace.</summary>
    public static Binding CreateBinding(string namespaceName, string key) =>
        CreateBinding(namespaceName + "." + key);
}
