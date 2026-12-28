using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus;

internal sealed class MenuSeparator : IMenuItem
{
    public string CommandId => string.Empty;
    public string Title => "-";

    internal static MenuSeparator Instance { get; } = new();

    private MenuSeparator()
    {
    }
}
