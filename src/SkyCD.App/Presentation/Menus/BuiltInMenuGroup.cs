using System.Collections.Generic;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus;

internal sealed record BuiltInMenuGroup(
    string CommandId, string Title, string Description, IReadOnlyCollection<IMenuItem> Submenus, bool Enabled = true)
    : IMenuItem;
