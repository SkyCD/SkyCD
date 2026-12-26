using System;
using SkyCD.UI.Localization;
using SkyCD.UI.Styles;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class ComponentTypeForwardersTests
{
    [Fact]
    public void EveryForwardedTypeResolvesThroughTheHostUiAssembly()
    {
        var hostAssembly = typeof(SkyCdTheme).Assembly;
        var forwarded = hostAssembly.GetForwardedTypes();

        Assert.Contains(typeof(LocalizationService), forwarded);
        Assert.All(forwarded, type => Assert.Same(
            type, Type.GetType($"{type.FullName}, {hostAssembly.GetName().Name}")));
    }
}
