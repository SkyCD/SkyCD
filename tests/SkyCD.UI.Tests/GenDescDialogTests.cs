using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.PluginHost;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities.Ui;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class GenDescDialogTests
{
    [AvaloniaTheory]
    [InlineData("DescriptionDialogView")]
    [InlineData("NfoSaveDialogView")]
    public async Task PackagedDialogOpensAndClosesInHostWindow(string viewName)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "PluginFixtures", "GenDesc");
        var context = new PluginLoadContext(directory);
        var owner = new Window();
        try
        {
            var assembly = context.LoadEntry(Path.Combine(directory, "SkyCD.Plugin.Feature.GenDesc.dll"));
            var viewType = assembly.GetType($"SkyCD.Plugin.Feature.GenDesc.Views.{viewName}", throwOnError: true)!;
            var content = Assert.IsAssignableFrom<Control>(Activator.CreateInstance(viewType));
            owner.Show();

            var api = new AvaloniaHostDialogApi(() => owner);
            var showing = api.ShowAsync(new HostWindowRequest("GenDesc", 640, 520, () => content));
            Dispatcher.UIThread.RunJobs();
            if (showing.IsCompleted)
            {
                await showing;
            }

            var dialog = Assert.IsType<Window>(TopLevel.GetTopLevel(content));
            Assert.Same(owner, dialog.Owner);
            Assert.Same(content, dialog.Content);
            Assert.True(dialog.IsVisible);

            var close = Assert.Single(content.GetVisualDescendants().OfType<Button>(), button => button.IsCancel);
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(dialog.IsVisible);
            await showing;
        }
        finally
        {
            owner.Close();
            context.Unload();
        }
    }
}
