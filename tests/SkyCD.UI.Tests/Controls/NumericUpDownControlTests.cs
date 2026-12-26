using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class NumericUpDownControlTests
{
    [AvaloniaFact]
    public async Task EditorAcceptsDigitsAndRejectsOtherTypedOrPastedText()
    {
        var input = new NumericUpDownControl { Minimum = 0, Maximum = 99, Value = 12 };
        var window = new Window { Content = input };
        window.Show();

        try
        {
            var editor = input.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(editor.Focus());
            editor.SelectAll();

            window.KeyTextInput("a");
            Assert.Equal("12", editor.Text);
            Assert.Equal("12", editor.SelectedText);

            window.KeyTextInput("34");
            Assert.Equal("34", editor.Text);

            var clipboard = Assert.IsAssignableFrom<IClipboard>(window.Clipboard);
            editor.SelectAll();
            await clipboard.SetTextAsync("5x");
            editor.Paste();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("34", editor.Text);

            await clipboard.SetTextAsync("56");
            editor.Paste();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("56", editor.Text);
        }
        finally
        {
            window.Close();
        }
    }
}
