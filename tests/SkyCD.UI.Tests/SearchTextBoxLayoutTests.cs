using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.SearchTextBox;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class SearchTextBoxLayoutTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void MagnifierUsesTheTextInsetAndSharesThePlaceholderCenter(bool compact)
    {
        var search = new SearchTextBox
        {
            PlaceholderText = "Nach MIME-Typen suchen",
            VerticalAlignment = VerticalAlignment.Center
        };
        var window = new Window { Content = search, Width = 260, Height = 120 };
        if (compact)
        {
            window.Classes.Add("compact");
        }

        try
        {
            window.Show();
            window.UpdateLayout();

            var icon = Assert.IsAssignableFrom<Control>(search.InnerLeftContent);
            var placeholder = search.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Name == "placeholder");
            var iconOrigin = icon.TranslatePoint(default, search)!.Value;
            var textOrigin = placeholder.TranslatePoint(default, search)!.Value;

            Assert.Equal(search.BorderThickness.Left + search.Padding.Left, iconOrigin.X);
            Assert.True(textOrigin.X > iconOrigin.X + icon.Bounds.Width);
            var iconCenter = iconOrigin.Y + icon.Bounds.Height / 2;
            var textCenter = textOrigin.Y + placeholder.Bounds.Height / 2;
            Assert.InRange(iconCenter - textCenter, -1, 1);
        }
        finally
        {
            window.Close();
        }
    }
}
