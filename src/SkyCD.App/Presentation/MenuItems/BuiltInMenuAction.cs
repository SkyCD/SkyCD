using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems;

internal abstract class BuiltInMenuAction : IMenuPluginCapability
{
    internal const string Edit = "Edit";
    internal const string Browser = "skycd.browser";
    internal const string Tree = "skycd.tree";

    public virtual IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];
    public abstract IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions { get; }

    internal sealed class Placement(string commandId, string titleKey, string location, int order,
        ICommand command, string? parameter = null, string? inputGesture = null) : IPositionedMenuItem
    {
        public string CommandId { get; } = commandId;
        public string Title => LocalizationService.Current.Get(titleKey);
        public string Location { get; } = location;
        public int Order { get; } = order;
        public byte[] Icon => [];
        public ICommand Command { get; } = command;
        public string? Parameter { get; } = parameter;
        public string? InputGesture { get; } = inputGesture;

        public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(Command.CanExecute(Parameter));

        public async Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Command.CanExecute(Parameter)) return;

            if (Command is IAsyncRelayCommand asyncCommand)
                await asyncCommand.ExecuteAsync(Parameter);
            else
                Command.Execute(Parameter);
        }
    }
}
