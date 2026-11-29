using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class GenDescOptionsTests
{
    [AvaloniaTheory]
    [InlineData("gendesc-info-files")]
    [InlineData("gendesc-post-descriptions")]
    public async Task PackagedPageRendersHighlightedEditor(string configurationId)
    {
        using var workspace = new TestWorkspace();
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory);
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var configurationType = assembly.GetType(
                "SkyCD.Plugin.Feature.GenDesc.Configuration.GenDescConfigurationPlugin", throwOnError: true)!;
            var capability = Assert.IsAssignableFrom<IPluginConfigurationCapability>(Activator.CreateInstance(configurationType));
            configurationType.GetProperty("TemplateDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(capability, workspace.Root);
            using var page = await capability.CreatePageAsync(new PluginConfigurationRequest { ConfigurationId = configurationId });
            var view = Assert.IsAssignableFrom<UserControl>(page.Content);
            var window = new Window { Content = view };
            try
            {
                window.Show();
                var tabs = Assert.Single(view.GetVisualDescendants().OfType<TabControl>());
                var editor = Assert.IsAssignableFrom<Control>(view.FindControl<Control>("HighlightedEditor"));
                var highlightedTab = Assert.Single(tabs.Items.OfType<TabItem>(), tab => tab.Content == editor);
                tabs.SelectedItem = highlightedTab;
                window.UpdateLayout();

                Assert.Contains(editor, window.GetVisualDescendants());
                Assert.NotEmpty(editor.GetVisualChildren());
            }
            finally { window.Close(); }
        }
        finally { context.Unload(); }
    }
}
