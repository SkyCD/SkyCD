using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace SkyCD.UI.Localization;

/// <summary>Explicit-source binding independent of a view's compiled data context.</summary>
public sealed class TranslateExtension(string key) : MarkupExtension
{
    public override object ProvideValue(System.IServiceProvider serviceProvider) => CreateBinding(key);

    public static Binding CreateBinding(string key) =>
        new($"[{key}]")
        {
            Source = LocalizationService.Current,
            Mode = BindingMode.OneWay
        };
}
