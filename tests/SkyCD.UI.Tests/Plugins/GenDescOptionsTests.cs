using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Loading;
using SkyCD.SDK.Localization.AutomaticTranslation;
using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Database.PluginData;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.SearchTextBox;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class GenDescOptionsTests
{
    [AvaloniaFact]
    public async Task TranslatorChoiceIsSavedInGenDescSettings()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var capabilityType = Assert.Single(assembly.GetTypes(),
                type => typeof(IPluginConfigurationCapability).IsAssignableFrom(type) && !type.IsAbstract);
            var service = new TranslatorChoices();
            var storage = new InMemoryPluginSettingsStorage("skycd.gendesc");
            var constructor = capabilityType.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
            var capability = Assert.IsAssignableFrom<IPluginConfigurationCapability>(constructor.Invoke(constructor.GetParameters()
                .Select(parameter => parameter.ParameterType == typeof(ITranslationService) ? (object)service :
                    parameter.ParameterType == typeof(IPluginDatabaseService) ? storage : parameter.DefaultValue).ToArray()));
            using var page = await capability.ConfigurationPages["gendesc-automatic-translator"].CreatePageAsync();
            var control = Assert.IsAssignableFrom<UserControl>(page.Content);
            var picker = Assert.IsType<ComboBox>(control.FindControl<ComboBox>("TranslatorPicker"));
            Assert.Equal(3, picker.Items.Count);
            picker.SelectedIndex = 2;

            Assert.True(await page.ValidateAsync());
            await page.CommitAsync();
            using var reopened = await capability.ConfigurationPages["gendesc-automatic-translator"].CreatePageAsync();
            var reopenedControl = Assert.IsAssignableFrom<UserControl>(reopened.Content);
            Assert.Equal(2, Assert.IsType<ComboBox>(reopenedControl.FindControl<ComboBox>("TranslatorPicker")).SelectedIndex);
        }
        finally
        {
            context.Unload();
        }
    }

    private sealed class TranslatorChoices : ITranslationService
    {
        public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators { get; } =
        [
            new("google/web", "Google Translate", "Google", new("web", "Unofficial"), []),
            new("deepl/free", "DeepL API Free", "DeepL", new("free", "Free"), [])
        ];

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) { }

        public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task TemplateTreeUsesCatalogTreeRowMetrics()
    {
        using var workspace = new TestWorkspace();
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var plugin = new DiscoveredPluginFactory(resolveDataStorage: _ => new InMemoryPluginSettingsStorage()).BuildFromAssembly(assembly);
            var capability = Assert.Single(plugin.Capabilities.OfType<IPluginConfigurationCapability>());
            capability.GetType().GetProperty("TemplateDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(capability, workspace.Root);
            using var page = await capability.ConfigurationPages["gendesc-info-files"].CreatePageAsync();
            var view = Assert.IsAssignableFrom<UserControl>(page.Content);
            var window = new Window { Content = view, Width = 720, Height = 440 };
            try
            {
                window.Show();
                var tree = Assert.Single(view.GetVisualDescendants().OfType<TreeView>());
                foreach (var item in tree.GetVisualDescendants().OfType<TreeViewItem>().ToArray())
                {
                    item.IsExpanded = true;
                }

                window.UpdateLayout();
                var items = tree.GetVisualDescendants().OfType<TreeViewItem>().ToArray();
                Assert.NotEmpty(items);
                Assert.All(items, item => Assert.Equal(new Thickness(0), item.Padding));

                var leaves = items.Where(item => item.ItemCount == 0).ToArray();
                Assert.NotEmpty(leaves);
                Assert.All(leaves, item => Assert.InRange(item.Bounds.Height, 24, 25));

                var indentedHeaders = items
                    .Select(item => item.GetVisualDescendants().OfType<Grid>()
                        .FirstOrDefault(grid => grid.Name == "PART_Header"))
                    .Where(header => header is { } && header.Margin.Left > 0)
                    .ToArray();
                Assert.NotEmpty(indentedHeaders);
                Assert.All(indentedHeaders, header => Assert.Equal(0, header!.Margin.Left % 12));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            context.Unload();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTheory]
    [InlineData("gendesc-info-files")]
    [InlineData("gendesc-post-descriptions")]
    public async Task PackagedPageProvidesEditableTemplateWithCompletion(string configurationId)
    {
        using var workspace = new TestWorkspace();
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var plugin = new DiscoveredPluginFactory(resolveDataStorage: _ => new InMemoryPluginSettingsStorage()).BuildFromAssembly(assembly);
            var capability = Assert.Single(plugin.Capabilities.OfType<IPluginConfigurationCapability>());
            capability.GetType().GetProperty("TemplateDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(capability, workspace.Root);
            using var page = await capability.ConfigurationPages[configurationId].CreatePageAsync();
            var view = Assert.IsAssignableFrom<UserControl>(page.Content);
            Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetVerticalScrollBarVisibility(view));
            var window = new Window { Content = view, Width = 720, Height = 440 };
            try
            {
                window.Show();
                var editor = Assert.IsAssignableFrom<Control>(view.FindControl<Control>("TemplateEditor"));
                var preview = Assert.IsType<TextBox>(view.FindControl<TextBox>("TemplatePreview"));
                Assert.Empty(view.GetVisualDescendants().OfType<TabControl>());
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
                Assert.IsType<Border>(editor.GetVisualParent());
                var mimeTypes = Assert.IsAssignableFrom<Control>(view.FindControl<Control>("TemplateMimeTypes"));
                Assert.False(mimeTypes.IsEffectivelyVisible);
                var selectedTemplate = tree.SelectedItem;
                var site = Assert.Single(tree.Items);
                var category = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                    site!.GetType().GetProperty("Children")!.GetValue(site)).Cast<object>().First();
                tree.SelectedItem = category;
                Assert.True(mimeTypes.IsEffectivelyVisible);
                Assert.Single(view.GetVisualDescendants().OfType<SearchTextBox>());
                Assert.False(editor.IsEffectivelyVisible);
                tree.SelectedItem = selectedTemplate;
                Assert.True(preview.IsEffectivelyVisible);
                Assert.True(preview.TranslatePoint(default, view)!.Value.Y > editor.TranslatePoint(default, view)!.Value.Y);
                Assert.NotEmpty(editor.GetVisualChildren());
                var grammarApplied = view.GetType().GetField("grammarApplied", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(true, grammarApplied.GetValue(view));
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
                Assert.Equal("2024", preview.Text);

                var editorId = Assert.IsType<string>(viewModel.GetType().GetProperty("EditorId")!.GetValue(viewModel));
                var file = Path.Combine(workspace.Root, editorId + ".tpl");
                Assert.DoesNotContain("{{ Year }}", File.ReadAllText(file).Split('\n').Last());
                Assert.True(await page.ValidateAsync());
                await page.CommitAsync();
                Assert.EndsWith("{{ Year }}", File.ReadAllText(file));
            }
            finally { window.Close(); }
        }
        finally { context.Unload(); }
    }
}
