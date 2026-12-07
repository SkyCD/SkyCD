using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class HeadlessHostDialogService : IHostDialogService
{
    public Task ShowAsync(HostWindowRequest request) => Task.CompletedTask;
}
