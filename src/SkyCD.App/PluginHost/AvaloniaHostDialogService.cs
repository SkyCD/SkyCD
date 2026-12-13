using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.App.PluginHost;

/// <summary>
/// Shows plugin-provided content in an owner-modal window when an owner is available.
/// </summary>
public sealed class AvaloniaHostDialogService(Func<Window?> ownerProvider) : IHostDialogService
{
    /// <inheritdoc />
    public async Task<QuestionResult> ShowAsync(string title, int width, int height,
        Func<Action<QuestionResult>, object> createContent)
    {
        ArgumentNullException.ThrowIfNull(createContent);
        return await Dispatcher.UIThread.InvokeAsync(() =>
            ownerProvider() is { } owner
                ? ShowCoreAsync(owner, title, width, height, createContent)
                : Task.FromResult(QuestionResult.Cancel)).ConfigureAwait(false);
    }

    private static Task<QuestionResult> ShowCoreAsync(Window owner, string title, int width, int height,
        Func<Action<QuestionResult>, object> createContent)
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Content = createContent(result => window.Close(result));
        return window.ShowDialog<QuestionResult>(owner);
    }
}
