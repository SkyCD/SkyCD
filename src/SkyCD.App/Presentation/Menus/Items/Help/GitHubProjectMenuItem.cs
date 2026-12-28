using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Items.Help;

internal sealed class GitHubProjectMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : ProjectWebsiteMenuItem(localizer, catalogViewModel)
{
    internal const string GitHubProjectUrl = "https://github.com/SkyCD/SkyCD";

    public override string CommandId => "skycd.git-hub";
    public override string? Description => Localizer.Get("core.menu.commands.git_hub");
    public override string Title => Localizer.Get(TextKeys.ProjectAreaInGitHub);
    protected override string FailedStatusKey => TextKeys.FailedToOpenGitHubArea;
    protected override string OpenedStatusKey => TextKeys.OpeningGitHubProjectArea;
    protected override string TargetUrl => GitHubProjectUrl;
}
