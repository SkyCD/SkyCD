using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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
    public async Task PackagedPageProvidesEditableTemplateWithCompletion(string configurationId)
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
            Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetVerticalScrollBarVisibility(view));
            var window = new Window { Content = view, Width = 720, Height = 440 };
            try
            {
                window.Show();
                var tabs = Assert.Single(view.GetVisualDescendants().OfType<TabControl>());
                var editor = Assert.IsAssignableFrom<Control>(view.FindControl<Control>("TemplateEditor"));
                Assert.Equal(2, tabs.Items.Count);
                Assert.Same(editor, Assert.IsType<TabItem>(tabs.SelectedItem).Content);
                window.UpdateLayout();

                var tree = Assert.Single(view.GetVisualDescendants().OfType<TreeView>());
                Assert.NotEmpty(tree.Items);
                Assert.NotNull(tree.SelectedItem);
                Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetVerticalScrollBarVisibility(tree));
                var treeHeight = tree.Bounds.Height;
                foreach (var item in tree.GetVisualDescendants().OfType<TreeViewItem>().ToArray())
                {
                    item.IsExpanded = true;
                }

                window.UpdateLayout();
                Assert.Equal(treeHeight, tree.Bounds.Height);
                var treeScroll = Assert.Single(tree.GetVisualDescendants().OfType<ScrollViewer>());
                Assert.True(treeScroll.Extent.Height > treeScroll.Viewport.Height);
                Assert.Contains(editor, window.GetVisualDescendants());
                Assert.NotEmpty(editor.GetVisualChildren());
                Assert.Equal(true, view.GetType().GetField("grammarApplied", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view));
                var editorType = editor.GetType();
                Assert.Equal(false, editorType.GetProperty("IsReadOnly")!.GetValue(editor));
                var viewModel = Assert.IsAssignableFrom<object>(view.DataContext);
                var body = viewModel.GetType().GetProperty("EditorBody")!;
                const string typed = "{{ Tit }}";
                editorType.GetProperty("Text")!.SetValue(editor, typed);
                Assert.Equal(typed, body.GetValue(viewModel));

                editorType.GetProperty("CaretOffset")!.SetValue(editor, "{{ Tit".Length);
                var textArea = Assert.IsAssignableFrom<InputElement>(editorType.GetProperty("TextArea")!.GetValue(editor));
                textArea.Focus();
                textArea.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Space,
                    KeyModifiers = KeyModifiers.Control
                });
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    label => label.Text == "Title" && label.IsEffectivelyVisible && label.Bounds.Height > 0);
                textArea.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("{{ Title }}", body.GetValue(viewModel));

                editorType.GetProperty("Text")!.SetValue(editor, "{{  }}");
                editorType.GetProperty("CaretOffset")!.SetValue(editor, 3);
                foreach (var character in "Yea")
                {
                    textArea.RaiseEvent(new TextInputEventArgs
                    {
                        RoutedEvent = InputElement.TextInputEvent,
                        Text = character.ToString()
                    });
                    Dispatcher.UIThread.RunJobs();
                }
                textArea.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("{{ Year }}", body.GetValue(viewModel));
            }
            finally { window.Close(); }
        }
        finally { context.Unload(); }
    }
}
