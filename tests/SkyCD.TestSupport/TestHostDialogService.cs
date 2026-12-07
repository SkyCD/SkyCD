using System;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.TestSupport;

public sealed class TestHostDialogService : IHostDialogService
{
    public static TestHostDialogService Instance { get; } = new();

    private TestHostDialogService()
    {
    }

    public Task<QuestionResult> ShowAsync(string title, int width, int height,
        Func<Action<QuestionResult>, object> createContent) =>
        Task.FromResult(QuestionResult.Cancel);
}
