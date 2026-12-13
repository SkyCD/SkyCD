using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using IconifyBundle;
using SkyCD.App.Icons;

namespace SkyCD.App.Views;

public partial class CliOutputWindow : Window
{
    public const string RedirectHint = "In Command Prompt, add 2>&1 | more to show output in the terminal.";

    public static IImage RedirectHintIcon { get; } = IconArtworkResolver.Create(Twemoji.Information);

    public CliOutputWindow(string output)
    {
        InitializeComponent();
        CommandOutput.Text = string.IsNullOrEmpty(output) ? "The command returned no output." : output;
        Opened += (_, _) => CommandOutput.Focus();
    }

    internal static void ShowOutput(string output) =>
        AppBuilder.Configure(() => new CliOutputApplication(output))
            .UsePlatformDetect()
            .WithInterFont()
            .StartWithClassicDesktopLifetime([], ShutdownMode.OnMainWindowClose);

    private void OnCloseClicked(object? sender, RoutedEventArgs args) => Close();

    private void OnRedirectHintGotFocus(object? sender, RoutedEventArgs args) =>
        ToolTip.SetIsOpen((Control)sender!, true);

    private void OnRedirectHintLostFocus(object? sender, RoutedEventArgs args) =>
        ToolTip.SetIsOpen((Control)sender!, false);

    private void OnRedirectHintReleased(object? sender, PointerReleasedEventArgs args)
    {
        var hint = (Control)sender!;
        hint.Focus();
        Dispatcher.UIThread.Post(() => ToolTip.SetIsOpen(hint, true), DispatcherPriority.Background);
    }

    private sealed class CliOutputApplication(string output) : Application
    {
        public override void Initialize()
        {
            var uiUri = new Uri("avares://SkyCD.UI/");
            Resources.MergedDictionaries.Add(new ResourceInclude(uiUri)
            {
                Source = new Uri(uiUri, "Styles/DesignTokens.axaml")
            });
            Styles.Add(new SimpleTheme());
            var componentsUri = new Uri("avares://SkyCD.UI.Components/");
            Styles.Add(new StyleInclude(componentsUri)
            {
                Source = new Uri(componentsUri, "Styles/ButtonStyles.axaml")
            });
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new CliOutputWindow(output);
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
