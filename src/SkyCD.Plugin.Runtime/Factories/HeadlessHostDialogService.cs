using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class HeadlessHostDialogService : IHostDialogService
{
    public Task<string?> ShowAsync(HostWindowRequest request) => Task.FromResult<string?>(null);
}
