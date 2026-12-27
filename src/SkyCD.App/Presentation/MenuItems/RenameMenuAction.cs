using System.Collections.Generic;
using System.Windows.Input;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.MenuItems;

internal sealed class RenameMenuAction(ICommand command) : BuiltInMenuAction
{
    public override IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions { get; } =
    [
        new Placement("skycd.rename.browser", TextKeys.Rename, Browser, 10, command, "list"),
        new Placement("skycd.rename.tree", TextKeys.Rename, Tree, 10, command, "tree")
    ];
}
