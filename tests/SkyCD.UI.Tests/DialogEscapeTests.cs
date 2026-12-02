using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class DialogEscapeTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddToList_EnterConfirmsOnlyValidInputAndEscapeCancels(bool hasName)
    {
        var ownerField = new TextBox();
        var owner = new Window { Content = ownerField };
        using var viewModel = new AddToListDialogViewModel(initialSourceMode: AddToListSourceMode.TitleOnly)
        {
            MediaName = hasName ? "Fixture title" : string.Empty
        };
        var dialog = new AddToListWindow { DataContext = viewModel };
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(ownerField.Focus());
            var result = dialog.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            var nameField = dialog.FindControl<TextBox>("MediaNameTextBox")!;
            Assert.True(nameField.Focus());

            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(hasName, viewModel.DialogAccepted);
            if (!hasName)
            {
                Assert.False(result.IsCompleted);
                dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.True(result.IsCompleted);
            Assert.Equal(hasName, await result);
            Assert.Same(ownerField, owner.FocusManager?.GetFocusedElement());
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape, false)]
    [InlineData(PhysicalKey.Enter, true)]
    public async Task AdvancedFind_KeyboardClosesModalAndRestoresOwnerFocus(PhysicalKey key, bool shouldOpen)
    {
        var ownerField = new TextBox();
        var owner = new Window { Content = ownerField };
        var match = new CatalogFindResult(new CatalogDocument { Id = "entry", Name = "Fixture.txt" },
            "Library / Fixture.txt", "Library");
        CatalogFindResult? opened = null;
        using var viewModel = new AdvancedCatalogFindDialogViewModel(navigate: result => opened = result)
        {
            Results = [match],
            SelectedResult = match
        };
        var dialog = new AdvancedCatalogFindWindow { DataContext = viewModel };
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(ownerField.Focus());
            var result = dialog.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            var list = dialog.FindControl<ListBox>("ResultsList")!;
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(match));
            Assert.True(row.Focus());
            Assert.Same(row, dialog.FocusManager?.GetFocusedElement());

            dialog.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.True(result.IsCompleted);
            Assert.Equal(shouldOpen, await result);
            Assert.Same(shouldOpen ? match : null, opened);
            Assert.Same(ownerField, owner.FocusManager?.GetFocusedElement());
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task AboutDialog_EscapeClosesTheActualModalWindow()
    {
        var owner = new Window();
        owner.Show();
        var viewModel = new AboutDialogViewModel();
        try
        {
            var dialog = new AboutWindow { DataContext = viewModel };
            var result = dialog.ShowDialog<bool?>(owner);
            Dispatcher.UIThread.RunJobs();

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.True(result.IsCompleted);
            Assert.True(await result);
            Assert.True(viewModel.DialogAccepted);
        }
        finally
        {
            owner.Close();
        }
    }
}
