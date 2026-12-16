using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform;
using SkyCD.UI.Controls.Wizards;
using SkyCD.UI.Dialogs;
using Avalonia.Threading;
using Avalonia.Themes.Simple;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.Disclosure;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Controls.Preview;
using SkyCD.UI.Controls.RichText;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;
using SkyCD.UI.Styles;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(SkyCD.UI.Standalone.Tests.StandaloneControlsTests))]

namespace SkyCD.UI.Standalone.Tests;

public sealed class StandaloneControlsTests
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<StandaloneApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [AvaloniaFact]
    public void LibraryThemeSupportsControlsWithoutDesktopAssets()
    {
        Assert.Equal("SkyCD.UI.Components", typeof(RichTextEditor).Assembly.GetName().Name);
        Assert.Equal("SkyCD.UI.Components", typeof(SkyCdComponentStyles).Assembly.GetName().Name);
        Assert.NotSame(typeof(RichTextEditor).Assembly, typeof(LocalizationService).Assembly);
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "SkyCD.App.dll")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "SkyCD.Presentation.dll")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "SkyCD.SDK.dll")));
        Assert.False(AssetLoader.Exists(new Uri("avares://SkyCD.UI.Components/Assets/skycd.ico")));

        var question = new QuestionDialog("Example", "Continue?");
        var wizard = new WizardWindow();
        Assert.Null(question.Icon);
        Assert.Null(wizard.Icon);

        var content = new TextBlock { Text = "Example content" };
        var disclosure = new ExpansionItem { Header = "Advanced settings", Content = content };
        var panel = new StackPanel
        {
            Children = { disclosure, new FolderPicker(), new ClassicToolbar(), new RichTextEditor(), new MediaPreviewPane() }
        };
        var window = new Window { Width = 480, Height = 540, Content = panel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var header = Assert.Single(disclosure.GetVisualDescendants().OfType<ToggleButton>());
            Assert.Equal(4, header.Padding.Left);
            Assert.Contains(header.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Advanced settings");
            Assert.Null(ToolTip.GetTip(header));
            Assert.DoesNotContain(content, disclosure.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));

            Assert.True(header.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Dispatcher.UIThread.RunJobs();

            Assert.True(disclosure.IsExpanded);
            Assert.Contains(content, disclosure.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void StandaloneCatalogProvidesCommonLabelsWithoutPluginOptionsCopy()
    {
        var localizer = new LocalizationService();
        ComponentTranslations.Register(localizer);
        var culture = CultureInfo.GetCultureInfo("en");

        Assert.Equal("Cancel", localizer.Get(UiKeys.Cancel, culture));
        const string appKey = "core.window.plugins.repository_hint";
        Assert.Equal(appKey, localizer.Get(appKey, culture));
        const string catalogKey = "core.dialog.catalog_password.title";
        Assert.Equal(catalogKey, localizer.Get(catalogKey, culture));
        Assert.Equal("Atšaukti", localizer.Get(UiKeys.Cancel, CultureInfo.GetCultureInfo("lt")));
    }

    private sealed class StandaloneApplication : Application
    {
        public override void Initialize()
        {
            ComponentTranslations.Register(LocalizationService.Current);
            Styles.Add(new SimpleTheme());
            Styles.Add(new SkyCdComponentStyles());
        }
    }
}
