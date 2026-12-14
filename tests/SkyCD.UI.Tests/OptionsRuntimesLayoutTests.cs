using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.UI.Controls.Grids;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsRuntimesLayoutTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void RuntimeSelectorsFitAtMinimumOptionsWidth(string language)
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
            var window = new OptionsWindow { DataContext = vm };
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            try
            {
                vm.SelectedSettingCategory = Assert.Single(vm.SettingCategories, category => category.Id == "runtimes");
                Dispatcher.UIThread.RunJobs();
                var localSelectors = window.GetVisualDescendants().OfType<RadioButton>()
                    .Where(button => button.IsEffectivelyVisible && button.DataContext is RuntimeInstallationRow { IsLocal: true })
                    .ToArray();
                Assert.Equal(2, localSelectors.Length);
                Assert.All(localSelectors, button => Assert.True(button.Bounds.Width > 0));
                var grids = window.GetVisualDescendants().OfType<SkyGrid>()
                    .Where(grid => grid.IsEffectivelyVisible).ToArray();
                Assert.Equal(2, grids.Length);
                Assert.All(grids, grid => Assert.Equal(5, grid.Items.Count));
                Assert.True(vm.HasVisibleCategoryContent);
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
