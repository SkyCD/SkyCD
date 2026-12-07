using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class HeadlessHostDialogService : IHostDialogService
{
    public Task<QuestionResult> ShowAsync(HostWindowRequest request) => Task.FromResult(QuestionResult.Cancel);
}
