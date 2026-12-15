using System;
using Avalonia.Controls;
using Avalonia.Layout;

namespace SkyCD.App.Views;

public sealed class StartupErrorWindow : Window
{
    public StartupErrorWindow(Exception failure)
    {
        Title = "SkyCD could not start";
        Width = 520;
        Height = 220;
        Content = CreateContent(failure);
    }

    internal static StackPanel CreateContent(Exception failure)
    {
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = "SkyCD could not finish starting.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = failure.GetBaseException().Message,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                }
            }
        };
    }
}
