using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #1055: the Plugins → Settings repository list renders like the other Options lists — list
/// actions aligned with the bordered list, editable user rows and a protected built-in row.
/// </summary>
public sealed class OptionsPluginsSettingsPageLayoutTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [AvaloniaFact]
    public void PluginFolderUsesTheSharedPickerAndCommitsOnEnterOrLostFocus()
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SelectedSettingCategory = viewModel.SettingCategories
            .Single(category => category.Id == "plugins-settings");
        var browseRequests = 0;
        viewModel.SetPluginPathBrowser(() =>
        {
            browseRequests++;
            return Task.CompletedTask;
        });
        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var picker = Assert.Single(window.GetVisualDescendants().OfType<FolderPicker>());
            var path = picker.FindControl<TextBox>("PathEditor")!;
            var browse = picker.FindControl<Button>("BrowseButton")!;
            var missing = Path.Combine(sandbox.Root, "missing");
            Assert.True(path.Focus());
            path.Text = missing;
            Assert.Equal(missing, viewModel.PluginPath);
            Assert.False(viewModel.HasPluginPathHint);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.True(viewModel.HasPluginPathHint);
            Assert.Equal(viewModel.PluginPathHint, picker.ValidationMessage);

            viewModel.InitializePluginPath(null);
            path.Text = missing;
            Assert.True(browse.Focus());
            Assert.True(viewModel.HasPluginPathHint);
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, browseRequests);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RepositoryList_AlignsListActionsWithTheListAndProtectsTheBuiltInRow()
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPluginRepositories(["https://repo.example/plugins.json"]);
        viewModel.SelectedSettingCategory = viewModel.SettingCategories
            .Single(category => category.Id == "plugins-settings");
        Dispatcher.UIThread.RunJobs();
        Assert.True(viewModel.ShowPluginsSettingsSection);

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        window.Width = 780;
        window.Height = 620;
        Dispatcher.UIThread.RunJobs();

        try
        {
            var list = window.GetVisualDescendants().OfType<SkyGrid>()
                .Single(control => ReferenceEquals(control.ItemsSource, viewModel.PluginRepositories));
            var add = window.GetVisualDescendants().OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, viewModel.AddPluginRepositoryCommand));

            var containerRight = Right(list, window);
            var actions = add.GetVisualAncestors().OfType<StackPanel>().First();
            Assert.InRange(Math.Abs(Right(actions, window) - containerRight), 0, 1.5);
            Assert.True(add.Bounds.Width > 0);

            Assert.True(list.Bounds.Width > 0, "The repository list must be visible.");
            Assert.True(list.Bounds.Height > 0);

            var rows = list.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
            Assert.Equal(2, rows.Length);
            Assert.True(rows[0].GetVisualDescendants().OfType<TextBox>().Single().IsReadOnly,
                "The built-in catalog row must stay read-only.");
            Assert.False(rows[1].GetVisualDescendants().OfType<TextBox>().Single().IsReadOnly,
                "User repository rows must stay editable.");

            var builtInRemove = rows[0].GetVisualDescendants().OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, viewModel.RemovePluginRepositoryCommand));
            var userRemove = rows[1].GetVisualDescendants().OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, viewModel.RemovePluginRepositoryCommand));
            Assert.False(builtInRemove.IsEffectivelyEnabled);
            Assert.True(userRemove.IsEffectivelyEnabled);
            Assert.Same(viewModel.PluginRepositories[0], viewModel.SelectedPluginRepository);

            userRemove.Command!.Execute(userRemove.CommandParameter);
            Assert.True(Assert.Single(viewModel.PluginRepositories).IsBuiltIn);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RepositoryHint_UsesTheSameDarkThemeTextStyleAsCustomPropertiesInstructions()
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SelectedSettingCategory = viewModel.SettingCategories
            .Single(category => category.Id == "plugins-settings");
        var window = new OptionsWindow { DataContext = viewModel, RequestedThemeVariant = ThemeVariant.Dark };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            var hintText = LocalizationService.Current.Get(AppUiKeys.PluginRepositoryHint);
            var hint = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == hintText);
            Assert.True(hint.IsEffectivelyVisible);
            var hintBrush = Assert.IsAssignableFrom<ISolidColorBrush>(hint.Foreground);

            viewModel.SelectedSettingCategory = viewModel.SettingCategories
                .Single(category => category.Id == "custom-properties");
            Dispatcher.UIThread.RunJobs();

            var descriptionText = LocalizationService.Current.Get(AppUiKeys.CustomPropertiesDescription);
            var description = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == descriptionText);
            Assert.True(description.IsEffectivelyVisible);
            var descriptionBrush = Assert.IsAssignableFrom<ISolidColorBrush>(description.Foreground);
            Assert.Equal(descriptionBrush.Color, hintBrush.Color);
            Assert.Equal(description.Opacity, hint.Opacity);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ScanStatus_ShowsACompactSpinnerAlignedBeforeTheStatusText()
    {
        var folder = Path.Combine(sandbox.Root, "plugins");
        Directory.CreateDirectory(folder);
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPluginPathScanner(async (_, token) =>
        {
            scanStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        });
        viewModel.SelectedSettingCategory = viewModel.SettingCategories
            .Single(category => category.Id == "plugins-settings");
        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        window.Width = 780;
        window.Height = 620;
        Dispatcher.UIThread.RunJobs();

        viewModel.PluginPath = folder;
        var scan = viewModel.RescanPluginPathCommand.ExecuteAsync(null);
        await scanStarted.Task;
        Dispatcher.UIThread.RunJobs();

        try
        {
            var status = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == LocalizationService.Current.Get(AppUiKeys.PluginScanInProgress));
            Assert.True(status.IsEffectivelyVisible);

            var row = Assert.IsType<StackPanel>(status.Parent);
            Assert.Equal(Orientation.Horizontal, row.Orientation);
            Assert.True(row.IsEffectivelyVisible);

            var spinner = Assert.Single(row.Children.OfType<PathIcon>());
            Assert.True(spinner.IsEffectivelyVisible);
            Assert.Same(spinner, row.Children[0]);
            Assert.Same(status, row.Children[1]);
            Assert.InRange(spinner.Bounds.Height, status.Bounds.Height * 0.7, status.Bounds.Height * 1.6);
            Assert.InRange(Math.Abs(spinner.Bounds.Center.Y - status.Bounds.Center.Y), 0, 1.5);

            var fieldColumn = Assert.IsType<StackPanel>(row.Parent);
            Assert.Empty(fieldColumn.Children.OfType<ProgressBar>());
        }
        finally
        {
            viewModel.PluginPath = string.Empty;
            await scan;
            window.Close();
        }
    }

    private static double Right(Visual visual, Visual relativeTo) =>
        visual.TranslatePoint(new Point(visual.Bounds.Width, 0), relativeTo)!.Value.X;
}
