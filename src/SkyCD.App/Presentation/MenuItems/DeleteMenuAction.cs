using System.Collections.Generic;
using System.Windows.Input;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.MenuItems;

internal sealed class DeleteMenuAction(ICommand command) : BuiltInMenuAction
{
    public override IReadOnlyCollection<IPositionedMenuItem> MenuContributions { get; } =
    [
        new Placement("skycd.delete.edit", TextKeys.Delete, Edit, 20, command, inputGesture: "Delete")
    ];

    public override IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions { get; } =
    [
        new Placement("skycd.delete.browser", TextKeys.Delete, Browser, 20, command, "list", "Delete"),
        new Placement("skycd.delete.tree", TextKeys.Delete, Tree, 20, command, "tree", "Delete")
    ];
}
