using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.UI.Dialogs;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public class LocalizationBindingTests
{
    [AvaloniaFact]
    public void AppStylesTranslateAnOpenQuestionDialogWhenCultureChanges()
    {
        var service = LocalizationService.Current;
        var originalCulture = service.CurrentCulture;
        var dialog = new QuestionDialog("Example", "Continue?");
        try
        {
            service.SetCulture(CultureInfo.GetCultureInfo("en"));
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var actions = dialog.FindControl<Panel>("Actions")!;
            var yes = actions.Children.OfType<Button>().First();
            Assert.Equal("Yes", yes.Content);

            service.SetCulture(CultureInfo.GetCultureInfo("lt"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Taip", service.Get(UiKeys.Yes));
            Assert.Equal("Taip", dialog.YesText);
            Assert.Equal("Taip", yes.Content);
        }
        finally
        {
            dialog.Close();
            service.SetCulture(originalCulture);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void OptionsSelection_UpdatesExistingControlAndCancelRestoresText()
    {
        var service = LocalizationService.Current;
        var originalServiceCulture = service.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            service.SetCulture(CultureInfo.GetCultureInfo("en"));
            var options = new OptionsDialogViewModel { SelectedTabIndex = 1 };
            var textBlock = new TextBlock();
            var binding = Assert.IsType<Binding>(new TranslateExtension(UiKeys.Cancel).ProvideValue(null!));
            using var subscription = textBlock.Bind(TextBlock.TextProperty, binding);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Cancel", textBlock.Text);

            options.SelectedLanguage = options.Languages.Single(language => language.CultureCode == "lt");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Atšaukti", textBlock.Text);
            Assert.True(options.ShowLanguageSection);

            options.CompleteLanguageSelection(false);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Cancel", textBlock.Text);
        }
        finally
        {
            service.SetCulture(originalServiceCulture);
            Dispatcher.UIThread.RunJobs();
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }
}
