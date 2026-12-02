using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.PluginHost;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class GenDescDialogTests
{
    [AvaloniaTheory]
    [InlineData("DescriptionDialogView", 1.0)]
    [InlineData("NfoSaveDialogView", 1.0)]
    [InlineData("DescriptionDialogView", 1.5)]
    [InlineData("NfoSaveDialogView", 1.5)]
    [InlineData("DescriptionDialogView", 2.0)]
    [InlineData("NfoSaveDialogView", 2.0)]
    public async Task PackagedDialogOpensAndClosesInHostWindow(string viewName, double scaling)
    {
        const string localizationNamespace = "plugins.skycd.ai-gendesc";
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory);
        var owner = new Window();
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var pluginType = assembly.GetType("SkyCD.Plugin.Feature.GenDesc.GenDescPlugin", throwOnError: true)!;
            var translations = Assert.IsAssignableFrom<ITranslationProvider>(Activator.CreateInstance(pluginType));
            LocalizationService.Current.Register(localizationNamespace, translations);
            var viewType = assembly.GetType($"SkyCD.Plugin.Feature.GenDesc.Views.{viewName}", throwOnError: true)!;
            var content = Assert.IsAssignableFrom<Control>(Activator.CreateInstance(viewType));
            owner.Show();

            var api = new AvaloniaHostDialogApi(() => owner);
            var (width, height) = viewName == "NfoSaveDialogView" ? (520, 240) : (640, 520);
            var showing = api.ShowAsync(new HostWindowRequest("GenDesc", width, height, () => content));
            Dispatcher.UIThread.RunJobs();
            if (showing.IsCompleted)
            {
                await showing;
            }

            var dialog = Assert.IsType<Window>(TopLevel.GetTopLevel(content));
            Assert.Same(owner, dialog.Owner);
            Assert.Same(content, dialog.Content);
            Assert.True(dialog.IsVisible);
            dialog.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, dialog.RenderScaling);

            var buttons = content.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible).ToArray();
            foreach (var button in buttons)
            {
                var topLeft = button.TranslatePoint(default, dialog)!.Value;
                var bottomRight = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), dialog)!.Value;
                Assert.InRange(topLeft.X, 0, dialog.ClientSize.Width);
                Assert.InRange(topLeft.Y, 0, dialog.ClientSize.Height);
                Assert.InRange(bottomRight.X, topLeft.X, dialog.ClientSize.Width);
                Assert.InRange(bottomRight.Y, topLeft.Y, dialog.ClientSize.Height);
            }

            var close = Assert.Single(buttons, button => button.IsCancel);
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(dialog.IsVisible);
            await showing;
        }
        finally
        {
            owner.Close();
            LocalizationService.Current.Unregister(localizationNamespace);
            context.Unload();
        }
    }
}
