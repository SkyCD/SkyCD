using System.Windows.Input;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.MenuItems;

internal interface IBuiltInMenuItem : IPositionedMenuItem
{
    internal const string Edit = "Edit";
    internal const string Browser = "skycd.browser";
    internal const string Tree = "skycd.tree";

    ICommand Command { get; }
    string? Parameter { get; }
    string? InputGesture { get; }
}
