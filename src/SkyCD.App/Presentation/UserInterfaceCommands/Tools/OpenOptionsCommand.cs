using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.Tools;

[ToolbarCategory(AppUiKeys.ToolsMenu, 18)]
internal sealed class OpenOptionsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(OpenOptionsCommand.Id, TextKeys.Options, "Tools", localizer,
        BuiltInToolbarArtwork.Options)
{
    internal const string Id = "skycd.options";

    public override string? Description => Localizer.Get("core.menu.commands.options");
    public override string? InputGesture => "Ctrl+Alt+O";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ShowOptions();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal OptionsDialogRequestedEventArgs CreateRequest(string? preselectCategoryId) => new()
    {
        Dialog = new OptionsDialogViewModel(),
        PreselectCategoryId = preselectCategoryId,
        Complete = (accepted, _, language) =>
        {
            if (accepted)
            {
                catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.OptionsSavedLanguage, language));
            }
        }
    };

    internal void ShowOptions(string? preselectCategoryId = null)
    {
        if (!catalogViewModel.RequestOptions(() => CreateRequest(preselectCategoryId)))
        {
            catalogViewModel.StatusText = Localizer.Get(TextKeys.OptionsDialogIsNotImplementedYet);
        }
    }
}
