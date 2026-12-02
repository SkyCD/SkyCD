using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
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
    [InlineData("en")]
    [InlineData("lt")]
    public void StatusIconLabelFitsAndSettingsFieldsRemainAligned(string language)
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
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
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
