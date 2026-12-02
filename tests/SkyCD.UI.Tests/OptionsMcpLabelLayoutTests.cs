using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsMcpLabelLayoutTests
{
    [AvaloniaTheory]
    [InlineData("en", 1.0)]
    [InlineData("lt", 1.0)]
    [InlineData("en", 1.5)]
    [InlineData("lt", 1.5)]
    [InlineData("en", 2.0)]
    [InlineData("lt", 2.0)]
    public void StatusIconLabelFitsAndSettingsFieldsRemainAligned(string language, double scaling)
    {
        var localization = LocalizationService.Current;
        var originalServiceCulture = localization.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(language));
            using var vm = new OptionsDialogViewModel(["English"]);
            vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "mcp");
            var window = new OptionsWindow { DataContext = vm };
            if (scaling > 1)
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
            }
            window.Show();
            try
            {
                window.SetRenderScaling(scaling);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(scaling, window.RenderScaling);
                var label = window.FindControl<TextBlock>("McpStatusIconLabel")!;
                Assert.True(label.IsEffectivelyVisible);
                using var layout = new TextLayout(label.Text!,
                    new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch),
                    label.FontSize, label.Foreground);
                Assert.True(label.Bounds.Width >= layout.Width,
                    $"The label needs {layout.Width}px but its column has {label.Bounds.Width}px.");

                var checkBox = Assert.Single(Assert.IsType<Grid>(label.GetVisualParent()).Children.OfType<CheckBox>());
                var url = window.FindControl<TextBox>("McpUrlTextBox")!;
                Assert.Equal(url.TranslatePoint(default(Point), window)!.Value.X,
                    checkBox.TranslatePoint(default(Point), window)!.Value.X, precision: 1);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            localization.SetCulture(originalServiceCulture);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }
}
