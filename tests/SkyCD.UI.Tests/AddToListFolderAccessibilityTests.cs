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
using SkyCD.UI.Components.Localization;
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
            var picker = window.FindControl<FolderPicker>("SourceFolderPicker")!;
            var path = picker.FindControl<TextBox>("PathEditor")!;
            var browse = picker.FindControl<Button>("BrowseButton")!;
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
            var picker = window.FindControl<FolderPicker>("SourceFolderPicker")!;
            var folderPathField = Assert.IsType<TextBox>(picker.FindControl<TextBox>("PathEditor"));
            var browseButton = Assert.IsType<Button>(picker.FindControl<Button>("BrowseButton"));
            var mediaNamePeer = ControlAutomationPeer.CreatePeerForElement(mediaNameField);
            var folderPathPeer = ControlAutomationPeer.CreatePeerForElement(folderPathField);
            var browsePeer = ControlAutomationPeer.CreatePeerForElement(browseButton);

            Assert.Equal(mediaName, mediaNamePeer.GetName());
            Assert.Equal(folderPath, folderPathPeer.GetName());
            Assert.Equal(browseFolder, browsePeer.GetName());
            Assert.Equal("...", browseButton.Content);
            Assert.Equal(localization.Get(UiKeys.Browse), ToolTip.GetTip(browseButton));
            Assert.Equal(default, mediaNameField.CornerRadius);
            Assert.Equal(default, folderPathField.CornerRadius);

            Assert.True(folderPathField.Focus());
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(browseButton, window.FocusManager?.GetFocusedElement());
            Assert.Null(viewModel.FolderPathValidationMessage);
            Assert.True(mediaNameField.Focus());
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(folderError, folderPathPeer.GetHelpText());
            Assert.Equal(folderError, browsePeer.GetHelpText());
            var field = folderPathField.GetVisualAncestors().OfType<LabeledInput>().Single();
            var row = Assert.IsType<Grid>(field.Editor);
            Assert.Contains("invalid", row.Classes);
            Assert.Same(row, browseButton.GetVisualParent());
            Assert.Same(row, folderPathField.GetVisualParent());
            Assert.True(browseButton.Bounds.Left > folderPathField.Bounds.Right);
            var validationPeer = ControlAutomationPeer.CreatePeerForElement(
                FeedbackFor(folderPathField));
            Assert.Equal(AutomationLiveSetting.Polite, validationPeer.GetLiveSetting());
            Assert.Equal(folderError, validationPeer.GetName());
            Assert.Equal(AutomationLiveSetting.Polite,
                ControlAutomationPeer.CreatePeerForElement(FeedbackFor(mediaNameField))
                    .GetLiveSetting());

            Assert.True(folderPathField.Focus());
            folderPathField.Text = "/test-folder";
            Assert.True(mediaNameField.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("/test-folder", viewModel.SourceValue);
            Assert.Null(viewModel.FolderPathValidationMessage);
            Assert.DoesNotContain("invalid", row.Classes);
        }
        finally
        {
            window?.Close();
            viewModel?.Dispose();
            localization.SetCulture(originalCulture);
        }
    }
    private static TextBlock FeedbackFor(TextBox editor) =>
        editor.GetVisualAncestors().OfType<LabeledInput>().Single().FindControl<TextBlock>("FeedbackText")!;
}
