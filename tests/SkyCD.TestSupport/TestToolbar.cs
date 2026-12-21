using System.Collections.Generic;
using SkyCD.SDK.UI.Toolbars;

namespace SkyCD.TestSupport;

public sealed record TestToolbar(string Id, string Title, int Order, IReadOnlyList<IToolbarButton> Buttons) : IToolbar;
