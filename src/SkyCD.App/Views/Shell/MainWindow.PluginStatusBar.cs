using System;
using Avalonia.Controls;
using Avalonia.Threading;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Plugins;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void OnStatusBarPluginsChanged(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded)
            {
                RefreshPluginStatusBar();
            }
        });

    private void RefreshPluginStatusBar()
    {
        PluginStatusBar.Children.Clear();
        foreach (var contribution in pluginManager.GetCapabilities<IStatusBarContribution>())
        {
            try
            {
                if (contribution.CreateStatusBarContent() is Control content)
                {
                    PluginStatusBar.Children.Add(content);
                }
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(contribution.GetType(), "status bar", exception);
            }
        }
    }
}
