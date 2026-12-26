using System;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed class DetailsColumnDefinition
{
    public required string Id { get; init; }

    public required string HeaderKey { get; init; }

    /// <summary>
    /// Optional menu label including access-key markers. Falls back to <see cref="HeaderKey"/> so a column
    /// whose header omits the mnemonic can still offer one in menus.
    /// </summary>
    public string? MenuHeaderKey { get; init; }

    public required string ValuePath { get; init; }

    /// <summary>Optional per-item value projection used by plugin-contributed columns.</summary>
    public Func<object?, string?>? ValueSelector { get; init; }

    public Func<BindingBase>? ValueBindingFactory { get; init; }

    public GridLength Width { get; init; } = new(1, GridUnitType.Star);

    public HorizontalAlignment HeaderAlignment { get; init; } = HorizontalAlignment.Left;

    public HorizontalAlignment ValueAlignment { get; init; } = HorizontalAlignment.Left;

    public bool IsRequired { get; init; }

    /// <summary>Renders the item icon and status indicator inside this column's row cell.</summary>
    public bool ShowsItemIcon { get; init; }

    public bool IsVisibleByDefault { get; init; } = true;

    /// <summary>
    /// Raw localized header including access-key markers; keep it for menu surfaces only.
    /// </summary>
    public string Header => LocalizationService.Current.Get(HeaderKey);

    /// <summary>
    /// Menu label including access-key markers, for the Arrange submenus.
    /// </summary>
    public string MenuHeader => LocalizationService.Current.Get(MenuHeaderKey ?? HeaderKey);

    /// <summary>
    /// Header without access-key markers for plain-text surfaces such as column headers.
    /// </summary>
    public string DisplayHeader => MnemonicText.Strip(Header);

    /// <summary>
    /// Creates a renderable column. A saved <paramref name="width"/> greater than zero overrides the
    /// catalog default width.
    /// </summary>
    public BrowserDetailsColumn CreateColumn(double? width = null) => new()
    {
        Id = Id,
        Header = DisplayHeader,
        ValuePath = ValuePath,
        ValueSelector = ValueSelector,
        ValueBindingFactory = ValueBindingFactory,
        Width = width is > 0 ? new GridLength(width.Value, GridUnitType.Pixel) : Width,
        HeaderAlignment = HeaderAlignment,
        ValueAlignment = ValueAlignment,
        IsRequired = IsRequired,
        ShowsItemIcon = ShowsItemIcon
    };
}
