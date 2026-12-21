using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Toolbars;

namespace SkyCD.TestSupport;

public sealed record TestToolbar(string Id, string Title, int Order, IReadOnlyList<IToolbarButton> Buttons) : IToolbar;
