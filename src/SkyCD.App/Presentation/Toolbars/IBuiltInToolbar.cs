using System.Collections.Generic;
using SkyCD.SDK.UI.Toolbars;

namespace SkyCD.Presentation.Toolbars;

internal interface IBuiltInToolbar : IToolbar
{
    new IReadOnlyList<IBuiltInToolbarButton> Buttons { get; }
}
