using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class CatalogPasswordWindow : Window
{
    internal CatalogPasswordWindow(string titleKey, string promptKey, string acceptKey)
    {
        InitializeComponent();
        var localization = LocalizationService.Current;
        Title = localization.Get(titleKey);
        Prompt.Text = localization.Get(promptKey);
        Accept.Content = localization.Get(acceptKey);
        Opened += (_, _) => Password.Focus();
    }

    private void OnAccept(object? sender, RoutedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(Password.Text))
        {
            var password = Password.Text;
            Password.Clear();
            Close(password);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs args)
    {
        Password.Clear();
        Close(null);
    }
}
