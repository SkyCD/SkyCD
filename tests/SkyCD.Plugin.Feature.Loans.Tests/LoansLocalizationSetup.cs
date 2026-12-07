using SkyCD.TestSupport;
using System.Runtime.CompilerServices;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Tests;

internal static class LoansLocalizationSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        LocalizationService.Current.Register(LoansKeys.Namespace, new LoansPlugin(TestHostDialogService.Instance));
}
