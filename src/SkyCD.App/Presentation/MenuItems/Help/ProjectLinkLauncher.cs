using System;
using System.Diagnostics;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal static class ProjectLinkLauncher
{
    internal static void Open(MainWindowViewModel window, ILocalizationService localizer, string url,
        string openingKey, string failureKey)
    {
        bool opened;
        try
        {
            opened = window.ExternalLinkOpener(url, static startInfo =>
            {
                using var process = Process.Start(startInfo);
            });
        }
        catch (Exception exception)
        {
            opened = false;
            window.ExternalLinkFailureLog?.Invoke($"External link launcher threw for {url}: {exception.Message}");
        }

        if (opened)
        {
            window.ShowTransientStatus(localizer.Get(openingKey));
            return;
        }

        window.ExternalLinkFailureLog?.Invoke($"Failed to open external link {url}.");
        window.StatusText = localizer.Format(failureKey, url);
    }
}
