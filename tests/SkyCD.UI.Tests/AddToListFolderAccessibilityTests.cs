using Avalonia.VisualTree;
using System.Linq;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using SkyCD.UI.Controls.Inputs;
using SkyCD.App.Views;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AddToListFolderAccessibilityTests
{
    [AvaloniaFact]
    public void TabAndShiftTabReachTheFolderPickerInFormOrder()
    {
        using var viewModel = new AddToListDialogViewModel(initialSourceMode: AddToListSourceMode.Folder);
        var window = new AddToListWindow { DataContext = viewModel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var name = window.FindControl<TextBox>("MediaNameTextBox")!;
            var path = window.FindControl<TextBox>("FolderPathTextBox")!;
            var browse = window.FindControl<Button>("BrowseFolderButton")!;
            Assert.True(name.Focus());

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Same(path, window.FocusManager?.GetFocusedElement());

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Same(browse, window.FocusManager?.GetFocusedElement());
            Assert.Contains(":focus-visible", browse.Classes);

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(path, window.FocusManager?.GetFocusedElement());

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(name, window.FocusManager?.GetFocusedElement());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "Select full name for selected media:", "Select Folder:", "Browse for folder",
        "Select a folder.")]
    [InlineData("lt", "Įveskite visą pasirinktos laikmenos pavadinimą:", "Pasirinkite aplanką:",
        "Naršyti aplanką", "Pasirinkite aplanką.")]
    public void FolderFieldsExposeLocalizedNamesAndLiveValidation(
        string cultureName, string mediaName, string folderPath, string browseFolder, string folderError)
    {
        var localization = LocalizationService.Current;
        var originalCulture = localization.CurrentCulture;
        AddToListDialogViewModel? viewModel = null;
        AddToListWindow? window = null;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            viewModel = new AddToListDialogViewModel(initialSourceMode: AddToListSourceMode.Folder);
            window = new AddToListWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var mediaNameField = Assert.IsType<TextBox>(window.FindControl<TextBox>("MediaNameTextBox"));
            var folderPathField = Assert.IsType<TextBox>(window.FindControl<TextBox>("FolderPathTextBox"));
            var browseButton = Assert.IsType<Button>(window.FindControl<Button>("BrowseFolderButton"));
            var mediaNamePeer = ControlAutomationPeer.CreatePeerForElement(mediaNameField);
            var folderPathPeer = ControlAutomationPeer.CreatePeerForElement(folderPathField);
            var browsePeer = ControlAutomationPeer.CreatePeerForElement(browseButton);

            Assert.Equal(mediaName, mediaNamePeer.GetName());
            Assert.Equal(folderPath, folderPathPeer.GetName());
            Assert.Equal(browseFolder, browsePeer.GetName());

            Assert.True(folderPathField.Focus());
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(folderError, folderPathPeer.GetHelpText());
            var validationPeer = ControlAutomationPeer.CreatePeerForElement(
                FeedbackFor(folderPathField));
            Assert.Equal(AutomationLiveSetting.Polite, validationPeer.GetLiveSetting());
            Assert.Equal(folderError, validationPeer.GetName());
            Assert.Equal(AutomationLiveSetting.Polite,
                ControlAutomationPeer.CreatePeerForElement(FeedbackFor(mediaNameField))
                    .GetLiveSetting());
        }
        finally
        {
            window?.Close();
            viewModel?.Dispose();
            localization.SetCulture(originalCulture);
        }
    }
    private static TextBlock FeedbackFor(TextBox editor) =>
        editor.GetVisualAncestors().OfType<LabeledTextBox>().Single().FindControl<TextBlock>("FeedbackText")!;
}
