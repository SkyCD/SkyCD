using System.Threading;
using Avalonia.Controls;

namespace SkyCD.App.Views;

internal sealed partial class InternetFileDownloadWindow : Window
{
    public InternetFileDownloadWindow()
    {
        InitializeComponent();
    }

    public InternetFileDownloadWindow(string fileName, CancellationTokenSource cancellation) : this()
    {
        FileNameText.Text = fileName;
        CancelDownloadButton.Click += (_, _) => cancellation.Cancel();
        Closing += (_, _) => cancellation.Cancel();
    }
}
