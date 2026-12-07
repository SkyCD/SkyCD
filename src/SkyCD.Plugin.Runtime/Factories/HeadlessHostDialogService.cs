using System;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class HeadlessHostDialogService : IHostDialogService
{
    public Task<QuestionResult> ShowAsync(string title, int width, int height,
        Func<Action<QuestionResult>, object> createContent) =>
        Task.FromResult(QuestionResult.Cancel);
}
