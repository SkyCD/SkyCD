using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Tests.Fixtures;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class RadioChoiceGroupTests
{
    [AvaloniaFact]
    public void LabelPrecedesOptionsAndClickChangesOnlyItsOwnGroup()
    {
        var view = new SampleRadioChoiceView();
        var window = new Window { Width = 320, Height = 300, Content = view };
        window.Show();
        try
        {
            var groups = view.GetVisualDescendants().OfType<RadioChoiceGroup>().ToArray();
            Assert.Equal(2, groups.Length);
            var firstGroup = groups[0];
            var label = firstGroup.FindControl<TextBlock>("GroupLabel")!;
            Assert.Equal(firstGroup.Label, label.Text);

            var options = firstGroup.Options.Cast<RadioButton>().ToArray();
            Assert.Equal(3, options.Length);
            var previousBottom = label.TranslatePoint(new Point(0, label.Bounds.Height), window)!.Value.Y;
            foreach (var option in options)
            {
                var top = option.TranslatePoint(default, window)!.Value.Y;
                Assert.True(top > previousBottom);
                previousBottom = top + option.Bounds.Height;
            }

            var target = options[1];
            var click = target.TranslatePoint(new Point(12, target.Bounds.Height / 2), window)!.Value;
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);

            var text = target.GetVisualDescendants().OfType<AccessText>().Single();
            var outline = target.GetVisualDescendants().OfType<Ellipse>().Single(shape => shape.Name == "border");
            var mark = target.GetVisualDescendants().OfType<Ellipse>().Single(shape => shape.Name == "checkMark");
            var labelLeft = label.TranslatePoint(default, window)!.Value.X;
            var outlineRight = outline.TranslatePoint(new Point(outline.Bounds.Width, 0), window)!.Value.X;
            var outlineLeft = outlineRight - outline.Bounds.Width;
            var textLeft = text.TranslatePoint(default, window)!.Value.X;
            Assert.True(outlineLeft > labelLeft);
            Assert.Equal(textLeft - outlineRight, outlineLeft - labelLeft, precision: 1);
            Assert.True(text.Bounds.Height > outline.Bounds.Height);
            Assert.Equal(0, outline.TranslatePoint(default, target)!.Value.Y, precision: 1);
            Assert.Equal(outline.Bounds.Height / 2,
                mark.TranslatePoint(default, target)!.Value.Y + mark.Bounds.Height / 2, precision: 1);

            Assert.False(options[0].IsChecked);
            Assert.True(target.IsChecked);
            Assert.False(options[2].IsChecked);
            Assert.True(Assert.IsType<RadioButton>(groups[1].Options[0]).IsChecked);
        }
        finally
        {
            window.Close();
        }
    }
}
