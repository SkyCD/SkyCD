using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private void InitializeDetailsColumnDrag()
    {
        DetailsColumnsList.RowReorderRequested += (_, e) =>
        {
            if (DataContext is OptionsDialogViewModel vm)
            {
                vm.MoveDetailsColumn(vm.DetailsColumns[e.SourceIndex], e.TargetIndex);
            }
        };
    }
}
