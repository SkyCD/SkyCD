using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Toolbars;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>A toolbar with the capability that owns its buttons.</summary>
public sealed record RegisteredToolbar(IProvidesToolbar Owner, string Id, string Title, int Order,
    IReadOnlyList<IToolbarButton> Buttons) : IToolbar;
