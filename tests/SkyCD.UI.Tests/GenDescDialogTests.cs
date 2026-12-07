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
using SkyCD.Plugin.Runtime.Factories;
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
        const string localizationNamespace = "plugins.feature.gendesc";
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory);
        var owner = new Window();
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var api = new AvaloniaHostDialogService(() => owner);
            var plugin = new DiscoveredPluginFactory(resolveDialogService: () => api).BuildFromAssembly(assembly);
            LocalizationService.Current.Register(localizationNamespace,
                Assert.Single(plugin.Capabilities.OfType<ITranslationProvider>()));
            var viewType = assembly.GetType($"SkyCD.Plugin.Feature.GenDesc.Views.{viewName}", throwOnError: true)!;
            Control? content = null;
            owner.Show();

            var (width, height) = viewName == "NfoSaveDialogView" ? (520, 240) : (640, 520);
            var showing = api.ShowAsync(new HostWindowRequest("GenDesc", width, height, complete =>
                content = Assert.IsAssignableFrom<Control>(
                    Activator.CreateInstance(viewType, (Action)(() => complete(QuestionResult.Cancel))))));
            Dispatcher.UIThread.RunJobs();
            if (showing.IsCompleted)
            {
                await showing;
            }

            Assert.NotNull(content);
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
            Assert.Equal(QuestionResult.Cancel, await showing);
        }
        finally
        {
            owner.Close();
            LocalizationService.Current.Unregister(localizationNamespace);
            context.Unload();
        }
    }

    [AvaloniaTheory]
    [InlineData(true, QuestionResult.Save)]
    [InlineData(false, QuestionResult.Cancel)]
    public async Task ShowAsyncReturnsTheButtonResultOrCancelOnDismissal(bool pressButton, QuestionResult expected)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var button = new Button();
            var service = new AvaloniaHostDialogService(() => owner);
            var showing = service.ShowAsync(new HostWindowRequest("Dialog", 100, 100, complete =>
            {
                button.Click += (_, _) => complete(QuestionResult.Save);
                return button;
            }));

            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<Window>(TopLevel.GetTopLevel(button));
            if (pressButton)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                dialog.Close();
            }

            Assert.Equal(expected, await showing);
        }
        finally
        {
            owner.Close();
        }
    }
}
