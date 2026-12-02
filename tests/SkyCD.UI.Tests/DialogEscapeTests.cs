using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class DialogEscapeTests
{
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
