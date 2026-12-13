using System;
using System.IO;

namespace SkyCD.App.Tests;

internal static class ComponentSource
{
    internal static string PathFor(params string[] parts) =>
        Path.Combine(AppContext.BaseDirectory, "ComponentSource", Path.Combine(parts));

    internal static string[] XamlFiles() =>
        Directory.GetFiles(PathFor("SkyCD.UI.Components"), "*.axaml", SearchOption.AllDirectories);

    internal static string Read(params string[] parts) => File.ReadAllText(PathFor(parts));
}
