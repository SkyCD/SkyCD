using SkyCD.App.DependencyInjection;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Database.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CatalogSaveMissingFormatTests
{
    [AvaloniaFact]
    public void Save_WhenFormatPluginIsUnavailable_CancelLeavesCatalogAndFileUnchanged()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("old.scd", "old");
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        var (window, viewModel, state) = CreateWindow(services, out var pickerCalls, out _);
        using var viewModelScope = viewModel;
        window.Show();
        try
        {
            PrepareCatalogSave(viewModel, state, services, target, "removed-format");
            Dispatcher.UIThread.RunJobs();

            viewModel.SaveCatalogCommand.Execute(null);
            var prompt = WaitForPrompt(window);

            Assert.Equal(LocalizationService.Current.Get(TextKeys.FailedToSaveCatalogFormatUnavailable),
                prompt.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text ==
                    LocalizationService.Current.Get(TextKeys.FailedToSaveCatalogFormatUnavailable)).Text);

            prompt.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            PumpUntil(() => window.OwnedWindows.Count == 0 && window.IsEnabled);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, pickerCalls());
            Assert.Equal("old", File.ReadAllText(target));
            Assert.True(viewModel.IsDirtyDocument);
            Assert.Equal(target, viewModel.CurrentCatalogPath);
            Assert.Equal("removed-format", viewModel.CurrentCatalogFormatId);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Save_WhenFormatPluginIsUnavailable_OkOpensSaveAsPickerAndSavesSelectedFormat()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("old.scd", "old");
        var newPath = workspace.GetPath("converted.new");
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        var (window, viewModel, state) = CreateWindow(services, out var pickerCalls, out var pickedOptions, newPath);
        using var viewModelScope = viewModel;
        window.Show();
        try
        {
            PrepareCatalogSave(viewModel, state, services, target, "removed-format");
            Dispatcher.UIThread.RunJobs();

            viewModel.SaveCatalogCommand.Execute(null);
            var prompt = WaitForPrompt(window);
            prompt.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            PumpUntil(() => !viewModel.IsDirtyDocument &&
                viewModel.CurrentCatalogFormatId == "new-format");

            Assert.Equal(1, pickerCalls());
            Assert.NotNull(pickedOptions());
            Assert.Equal(LocalizationService.Current.Get(TextKeys.SaveCatalogAs), pickedOptions()!.Title);
            Assert.Equal("old", File.ReadAllText(target));
            Assert.Equal("new", File.ReadAllText(newPath));
            Assert.Equal(newPath, viewModel.CurrentCatalogPath);
            Assert.Equal("new-format", viewModel.CurrentCatalogFormatId);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveAndExportKeepTheirCatalogStateBehavior(bool export)
    {
        using var workspace = new TestWorkspace();
        var original = workspace.CreateFile("original.new", "old");
        var exported = workspace.GetPath("report.txt");
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        var (window, viewModel, state) = CreateWindow(services, out var pickerCalls, out _, exported);
        using var viewModelScope = viewModel;
        window.Show();
        try
        {
            PrepareCatalogSave(viewModel, state, services, original, "new-format");
            Dispatcher.UIThread.RunJobs();

            if (export)
            {
                viewModel.ExportCatalogCommand.Execute(null);
                var status = LocalizationService.Current.Format(TextKeys.ExportedCatalogTo, "report.txt");
                PumpUntil(() => viewModel.StatusText == status);

                Assert.Equal(1, pickerCalls());
                Assert.Equal("exported", File.ReadAllText(exported));
                Assert.Equal("old", File.ReadAllText(original));
                Assert.True(viewModel.IsDirtyDocument);
            }
            else
            {
                viewModel.SaveCatalogCommand.Execute(null);
                PumpUntil(() => !viewModel.IsDirtyDocument);

                Assert.Equal(0, pickerCalls());
                Assert.Equal("new", File.ReadAllText(original));
            }

            Assert.Equal(original, viewModel.CurrentCatalogPath);
            Assert.Equal("new-format", viewModel.CurrentCatalogFormatId);
            Assert.Equal(original, state.Path);
            Assert.Equal("new-format", state.FileFormatId);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }

    private static (MainWindow Window, MainWindowViewModel ViewModel, OpenCatalogState State) CreateWindow(
        DryIoc.IContainer services, out Func<int> pickerCalls, out Func<FilePickerSaveOptions?> pickedOptions,
        string? pickedPath = null)
    {
        var calls = 0;
        FilePickerSaveOptions? options = null;
        var provider = CreateProxy<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanSave" => true,
            "SaveFilePickerWithResultAsync" => Pick((FilePickerSaveOptions)args![0]!, pickedPath),
            _ => throw new NotSupportedException(method.Name)
        });
        pickerCalls = () => calls;
        pickedOptions = () => options;

        var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        typeof(MainWindow).GetField("fileFormatManager", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, new FileFormatManager([new PickedFormat(), new PickedExporter()]));
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, provider);
        window.DataContext = viewModel;

        return (window, viewModel, services.Resolve<OpenCatalogState>());

        Task<SaveFilePickerResult> Pick(FilePickerSaveOptions request, string? path)
        {
            calls++;
            options = request;
            if (path is null)
            {
                return Task.FromResult(default(SaveFilePickerResult));
            }

            var file = CreateProxy<IStorageFile>((method, _) => method.Name switch
            {
                "get_Path" => new Uri(path),
                "Dispose" => null,
                _ => throw new NotSupportedException(method.Name)
            });
            return Task.FromResult(new SaveFilePickerResult
            {
                File = file,
                SelectedFileType = request.FileTypeChoices![0]
            });
        }
    }

    private static void PrepareCatalogSave(MainWindowViewModel viewModel, OpenCatalogState state,
        DryIoc.IContainer services, string target, string formatId)
    {
        var repository = (CatalogDocumentRepository)services.Resolve<RepositoryManager>().For<CatalogDocument>();
        state.Attach(repository);
        state.Path = target;
        state.FileFormatId = formatId;
        viewModel.CurrentCatalogPath = target;
        viewModel.CompleteOpenCatalog(formatId);
        viewModel.IsDirtyDocument = true;
    }

    private static QuestionDialog WaitForPrompt(MainWindow window)
    {
        QuestionDialog? prompt = null;
        PumpUntil(() => (prompt = window.OwnedWindows.OfType<QuestionDialog>().SingleOrDefault()) is not null);
        return prompt!;
    }

    private static void PumpUntil(Func<bool> condition, int timeoutMs = 30_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "The catalog save flow did not reach the expected state in time.");
    }

    private static T CreateProxy<T>(Func<MethodInfo, object?[]?, object?> invoke) where T : class
    {
        var proxy = DispatchProxy.Create<T, StorageProxy>();
        ((StorageProxy)(object)proxy).Call = invoke;
        return proxy;
    }

    public class StorageProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Call { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Call(targetMethod!, args);
    }

    private sealed class PickedFormat : IFileReaderCapability, IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } =
            new("new-format", "New format", [".new"], [], true, true) { Priority = 1 };

        public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken = default)
        {
            const string content = "new";
            File.WriteAllText(destinationPath, content);
            return Task.FromResult((long)content.Length);
        }
    }

    private sealed class PickedExporter : IFileExporterCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } =
            new("test-export", "Test export", [".txt"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken = default)
        {
            await File.WriteAllTextAsync(destinationPath, "exported", cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }
}
