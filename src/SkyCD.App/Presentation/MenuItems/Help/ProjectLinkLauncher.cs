using System;
using System.Diagnostics;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal static class ProjectLinkLauncher
{
    internal static void Open(MainWindowViewModel catalogViewModel, ILocalizationService localizer, string url,
        string openingKey, string failureKey)
    {
        bool opened;
        try
        {
            opened = catalogViewModel.ExternalLinkOpener(url, static startInfo =>
            {
                using var process = Process.Start(startInfo);
            });
        }
        catch (Exception exception)
        {
            opened = false;
            catalogViewModel.ExternalLinkFailureLog?.Invoke($"External link launcher threw for {url}: {exception.Message}");
        }

        if (opened)
        {
            catalogViewModel.ShowTransientStatus(localizer.Get(openingKey));
            return;
        }

        catalogViewModel.ExternalLinkFailureLog?.Invoke($"Failed to open external link {url}.");
        catalogViewModel.StatusText = localizer.Format(failureKey, url);
    }
}
