using SkyCD.App.PluginHost;
using SkyCD.App.Exceptions;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Core.Localization;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Core.Catalog;
using SkyCD.App.Localization;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DryIoc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using SkyCD.Core.DependencyInjection;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.UI.Controls.Lists;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    internal static (string Title, string Question, QuestionButtons Buttons, IReadOnlyList<string> Details) BuildSaveDataLossQuestion(CatalogSavePreview preview)
    {
        var localization = LocalizationService.Current;
        var hasCompatibilityAdvisory = CatalogDataLossText.HasCompatibilityAdvisory(preview.Items);
        return (
            localization.Get(hasCompatibilityAdvisory ? AppUiKeys.SaveWarningTitle : AppUiKeys.SaveDataLoss),
            localization.Format(hasCompatibilityAdvisory ? AppUiKeys.FormatWarningIntro : AppUiKeys.SaveDataLossIntro,
                preview.FormatDisplayName),
            QuestionButtons.SaveAnywayCancel,
            CatalogDataLossText.BuildLines(preview.Items));
    }

    internal static FilePickerSaveOptions BuildExportPickerOptions(
        FileFormatFilterCollection filters,
        IReadOnlyList<FileFormatDescriptor> formats,
        string title,
        string? lastExportFormatId)
    {
        var suggestedIndex = 0;
        if (!string.IsNullOrWhiteSpace(lastExportFormatId))
        {
            for (var index = 0; index < formats.Count; index++)
            {
                if (formats[index].FormatId.Equals(lastExportFormatId, StringComparison.OrdinalIgnoreCase))
                {
                    suggestedIndex = index;
                    break;
                }
            }
        }

        return new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = "catalog",
            DefaultExtension = formats[suggestedIndex].Extensions.FirstOrDefault()?.Trim().TrimStart('.'),
            SuggestedFileType = suggestedIndex < filters.Count ? filters[suggestedIndex] : null,
            FileTypeChoices = filters,
            ShowOverwritePrompt = true
        };
    }

    internal static (string Title, string Question, IReadOnlyList<string> Details) BuildCatalogOpenErrorMessage(string path, Exception failure)
    {
        var localization = LocalizationService.Current;
        return (localization.Get(TextKeys.OpenCatalog),
            localization.Get(TextKeys.FailedToReadSelectedCatalog), [path, DescribeCatalogOpenError(failure)]);
    }

    private static string? DescribeCatalogFileFailure(Exception failure)
    {
        var pluginId = FileFormatManager.GetFailurePluginId(failure);
        if (pluginId is null)
        {
            return null;
        }

        // Catalog readers wrap invalid data to distinguish it from setup failures.
        var cause = failure is FileFormatReadFailedException { InnerException: { } inner } ? inner : failure;
        return LocalizationService.Current.FindExceptionTranslation(cause, pluginId);
    }

    private static string DescribeCatalogOpenError(Exception failure)
    {
        var localization = LocalizationService.Current;
        return failure switch
        {
            DuplicateCatalogEntryIdException duplicate =>
                localization.Format(TextKeys.CatalogOpenDuplicateEntry, duplicate.EntryId),
            InvalidCatalogPayloadException => localization.Get(TextKeys.CatalogOpenUnsupportedPayload),
            _ => DescribeCatalogFileFailure(failure) ?? localization.DescribeException(failure.InnerException ?? failure)
        };
    }

    private void OnNewCatalogRequested(object? sender, EventArgs e) => _ = RunUiActionAsync(catalogFiles.NewAsync);

    private void OnOpenCatalogRequested(object? sender, EventArgs e) => _ = RunUiActionAsync(catalogFiles.OpenAsync);

    private void OnSaveCatalogRequested(object? sender, EventArgs e) =>
        _ = RunUiActionAsync(SaveCatalogRequestedAsync);

    private async Task SaveCatalogRequestedAsync()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await catalogFiles.SaveCatalogAsync(vm);
        }
    }

    private void OnSaveCatalogAsRequested(object? sender, EventArgs e) =>
        _ = RunUiActionAsync(SaveCatalogAsRequestedAsync);

    private async Task SaveCatalogAsRequestedAsync()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await catalogFiles.SaveCatalogAsync(vm, saveAs: true);
        }
    }

    private void OnExportCatalogRequested(object? sender, EventArgs e) =>
        _ = RunUiActionAsync(ExportCatalogRequestedAsync);

    private async Task ExportCatalogRequestedAsync()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await catalogFiles.ExportCatalogAsync(vm);
        }
    }

    private sealed class CatalogFileActions(MainWindow window)
    {
        private static readonly Lazy<TextWriter> exportErrorWriter = new(CliStdIo.CreateErrorWriter);
        private static readonly IStringLocalizer PickerLocalizer = new PropertyValueLocalizer();

        public Task? LoadTask { get; private set; }

        public async Task NewAsync()
        {
            if (window.DataContext is not MainWindowViewModel vm)
            {
                return;
            }

            if (vm.IsDirtyDocument)
            {
                var decision = await ShowUnsavedChangesPromptAsync(AppUiKeys.SaveCatalogConfirmation);
                if (decision == UnsavedChangesDecision.Cancel)
                {
                    return;
                }

                if (decision == UnsavedChangesDecision.Save && !await SaveCatalogAsync(vm))
                {
                    return;
                }
            }

            // The new catalog runs on the shared working database, so the previous catalog's background sync must
            // stop before that database is cleared and handed to the new view model.
            await vm.SuspendBackgroundMediaSyncAsync();
            if (!ReferenceEquals(window.DataContext, vm))
            {
                return;
            }

            MainWindowViewModel? newCatalog = null;
            try
            {
                newCatalog = MainWindowViewModel.CreateNewCatalog(window.repositoryManager);
                newCatalog.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
                newCatalog.RefreshPluginModalServices(ServiceProvider.Resolve<ModalExtensionManager>());
                App.RefreshMediaServices(newCatalog);
                newCatalog.RefreshMetadataWorkflow(ServiceProvider.Resolve<MediaExtensionManager>());
                newCatalog.RefreshContentFilterServices(ServiceProvider.Resolve<ContentFilterExtensionManager>());
                newCatalog.ApplySessionState(vm.CurrentViewMode, vm.CurrentSortMode, vm.IsStatusBarVisible, vm.IsSortDescending);
                newCatalog.ApplyDetailsColumnSettings(vm.GetDetailsColumnSettings());
            }
            catch (Exception ex)
            {
                newCatalog?.Dispose();
                vm.ResumeBackgroundMediaSync();
                vm.StatusText = LocalizationService.Current.Format(TextKeys.FailedToCreateNewCatalog,
                    LocalizationService.Current.DescribeException(ex.GetBaseException()));
                return;
            }

            CatalogPropertyProtection.CatalogPassword = null;
            CatalogPropertyProtection.NextSavePassword = null;
            window.openCatalogState.FormatMetadata = null;
            newCatalog.AttachOpenCatalogState(window.openCatalogState, ServiceProvider.Resolve<CatalogServiceHost>());
            window.DataContext = newCatalog;
            window.openCatalogState.AdvanceGeneration();
            window.sessionState.SaveCatalogPath(null);
            await App.SynchronizeLiveSourcesAsync(window.pluginManager);
        }

        private bool isOpening;

        public async Task OpenAsync()
        {
            if (isOpening || LoadTask is { IsCompleted: false })
            {
                return;
            }

            isOpening = true;
            try
            {
                await OpenCoreAsync();
            }
            finally
            {
                isOpening = false;
            }
        }

        private async Task OpenCoreAsync()
        {
            if (window.DataContext is not MainWindowViewModel vm)
            {
                return;
            }

            window.EnsureFileFormatProvidersLoaded();

            if (vm.IsDirtyDocument)
            {
                var decision = await ShowUnsavedChangesPromptAsync(AppUiKeys.SaveCatalogConfirmation);
                if (decision == UnsavedChangesDecision.Cancel)
                {
                    return;
                }

                if (decision == UnsavedChangesDecision.Save && !await SaveCatalogAsync(vm))
                {
                    return;
                }
            }

            var fileTypeChoices = window.fileFormatManager.GetOpenFilters()
                .ToFilePickerTypes(
                    allSupportedFilesLabel: PickerLocalizer[ColumnValueKeys.AllSupportedFiles].Value,
                    allFilesLabel: PickerLocalizer[ColumnValueKeys.AllFiles].Value);

            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = LocalizationService.Current.Get(TextKeys.OpenCatalog),
                AllowMultiple = false,
                FileTypeFilter = fileTypeChoices
            });

            var localPath = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(localPath) || LoadTask is { IsCompleted: false })
            {
                return;
            }

            try
            {
                await LoadAsync(localPath);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (UnsupportedFileFormatException)
            {
                var extension = Path.GetExtension(localPath);
                var readableExtensions = window.fileFormatManager.GetReadableFormats()
                    .SelectMany(static format => format.Extensions)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var supportedText = readableExtensions.Length == 0
                    ? LocalizationService.Current.Get(TextKeys.None)
                    : string.Join(", ", readableExtensions);

                vm.StatusText = string.IsNullOrWhiteSpace(extension)
                    ? LocalizationService.Current.Format(TextKeys.FailedToOpenCatalogUnsupportedFileFormatReadableExtensions, supportedText)
                    : LocalizationService.Current.Format(TextKeys.FailedToOpenCatalogNoReadableHandlerMappedForReadableExtensions, extension, supportedText);
            }
            catch (FileFormatHandlerResolutionException)
            {
                vm.StatusText = LocalizationService.Current.Get(TextKeys.FailedToOpenCatalogFileFormatHandlerIsUnavailableCheckPluginSettings);
            }
            catch (FileFormatNotReadableException ex)
            {
                vm.StatusText = LocalizationService.Current.Format(TextKeys.FailedToOpenCatalogPluginCannotReadThisFormat, LocalizationService.Current.DescribeException(ex));
            }
            catch (FileFormatReadFailedException ex)
            {
                vm.StatusText = LocalizationService.Current.Format(TextKeys.FailedToOpenCatalogPluginReadError, DescribeCatalogOpenError(ex));
                await ShowCatalogOpenErrorAsync(localPath, ex);
            }
            catch (Exception ex) when (ex is DuplicateCatalogEntryIdException or InvalidCatalogPayloadException
                or InvalidImportedPathException or DuplicateImportedPathException or InvalidImportedParentException)
            {
                vm.StatusText = LocalizationService.Current.Format(TextKeys.FailedToOpenCatalog, DescribeCatalogOpenError(ex));
                await ShowCatalogOpenErrorAsync(localPath, ex);
            }
            catch (Exception ex) when (ex is DuplicateNativeJsonPropertyException or DuplicateNativeJsonPathException
                or UnrepresentableNativeJsonPathException)
            {
                await QuestionDialog.AskAsync(
                    LocalizationService.Current.Get(TextKeys.OpenCatalog), LocalizationService.Current.DescribeException(ex), QuestionButtons.Ok, icon: QuestionIcon.Error);
            }
            catch (Exception ex)
            {
                vm.StatusText = LocalizationService.Current.Format(TextKeys.FailedToOpenCatalog, DescribeCatalogFileFailure(ex) ?? LocalizationService.Current.DescribeException(ex));
            }
        }

        public async Task<bool> SaveCatalogAsync(MainWindowViewModel vm, bool saveAs = false)
        {
            var targetPath = saveAs ? null : vm.CurrentCatalogPath;
            var selectedFormatId = saveAs ? null : vm.CurrentCatalogFormatId;
            var choosingDestination = string.IsNullOrWhiteSpace(targetPath);
            if (choosingDestination)
            {
                var options = CatalogSavePicker.Create(
                    ensureFileFormatManager: () =>
                    {
                        window.EnsureFileFormatProvidersLoaded();
                        return window.fileFormatManager;
                    },
                    LocalizationService.Current.Get(saveAs ? TextKeys.SaveCatalogAs : TextKeys.SaveCatalog),
                    saveAs ? PickerLocalizer[ColumnValueKeys.AllFiles].Value : null,
                    out var saveFormats);
                if (options is null)
                {
                    await ShowSaveErrorAsync(LocalizationService.Current.Get(
                        TextKeys.FailedToSaveCatalogNoWritableFileFormatCheckPluginSettings));
                    return false;
                }

                var result = await window.StorageProvider.SaveFilePickerWithResultAsync(options);
                targetPath = result.File?.TryGetLocalPath();
                selectedFormatId = CatalogSavePicker.ResolveSelectedFormatId(options, saveFormats, result.SelectedFileType);
            }

            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return false;
            }

            window.logger.LogInformation("Saving catalog ({Extension}).", Path.GetExtension(targetPath));
            try
            {
                var tags = ((TagDocumentRepository)window.repositoryManager.For<TagDocument>()).GetOrdered();
                var catalogId = CatalogSaveHostApi.GetCatalogId(window.openCatalogState);
                var catalogMetadata = CatalogSaveHostApi.CollectCatalogMetadata(window.pluginManager, catalogId);
                var scopeItems = CatalogScopeDataService.Collect(
                    window.virtualCollectionRepository.GetOrdered(),
                    window.statusVariantRepository.GetOrdered(),
                    tags,
                    window.pluginManager.GetCapabilities<ICatalogAuxiliaryDataProvider>());
                var source = new CatalogWriteSource(window.openCatalogState, tags, catalogMetadata,
                    CatalogSaveHostApi.GetCatalogSecretPropertyNames(window.pluginManager));
                var savedFormatId = await new CatalogSaveService(window.fileFormatManager).SaveRepositoryAsync(
                    targetPath, selectedFormatId, source, scopeItems,
                    choosingDestination ? preview => ConfirmSaveDataLossAsync(preview) : null,
                    ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null, forExport: false,
                    sourceMetadata: window.openCatalogState.FormatMetadata);
                if (savedFormatId is null)
                {
                    window.logger.LogInformation("Catalog save was declined.");
                    return false;
                }

                if (window.openCatalogState.FormatMetadata?.AppliesTo(savedFormatId) == false)
                    window.openCatalogState.FormatMetadata = null;
                if (saveAs) vm.CompleteSaveCatalogAs(targetPath, savedFormatId);
                else vm.CompleteSaveCatalog(targetPath, savedFormatId);
                window.sessionState.SaveCatalogPath(targetPath);
                window.logger.LogInformation("Saved catalog with format {FormatId}.", savedFormatId);
                return true;
            }
            catch (CatalogSaveStagingException ex)
            {
                window.logger.LogError("Catalog save failed: {Details}", SecretSanitizer.Sanitize(ex.ToString()));
                await ShowSaveErrorAsync(LocalizationService.Current.Format(
                    TextKeys.FailedToSaveCatalogStaging, ex.DirectoryPath));
                if (!saveAs)
                {
                    return await SaveCatalogAsync(vm, saveAs: true);
                }

                return false;
            }
            catch (CatalogSaveIOException ex)
            {
                window.logger.LogError("Catalog save failed: {Details}", SecretSanitizer.Sanitize(ex.ToString()));
                await ShowSaveErrorAsync(LocalizationService.Current.Format(
                    OperatingSystem.IsWindows()
                        ? TextKeys.FailedToSaveCatalogAccessDenied
                        : TextKeys.FailedToSaveCatalogAccessDeniedUnix,
                    ex.DirectoryPath));
                if (!saveAs)
                {
                    return await SaveCatalogAsync(vm, saveAs: true);
                }

                return false;
            }
            catch (Exception ex)
            {
                window.logger.LogError("Catalog save failed: {Details}", SecretSanitizer.Sanitize(ex.ToString()));
                await ShowSaveErrorAsync(LocalizationService.Current.Format(TextKeys.FailedToSaveCatalog,
                    DescribeCatalogFileFailure(ex) ?? LocalizationService.Current.DescribeException(ex)));
                return false;
            }
        }

        private static Task ShowCatalogOpenErrorAsync(string path, Exception failure)
        {
            var (title, question, details) = BuildCatalogOpenErrorMessage(path, failure);
            return QuestionDialog.AskAsync(title, question, QuestionButtons.Ok, details, QuestionIcon.Error);
        }

        private static Task ShowSaveErrorAsync(string message) =>
            QuestionDialog.AskAsync(
                LocalizationService.Current.Get(TextKeys.SaveCatalog), message, QuestionButtons.Ok, icon: QuestionIcon.Error);

        public async Task ExportCatalogAsync(MainWindowViewModel vm)
        {
            window.EnsureFileFormatProvidersLoaded();
            var manager = window.fileFormatManager;
            var filters = manager.GetExportFilters(out var formats);
            if (filters.Count == 0)
            {
                window.logger.LogWarning("Catalog export is unavailable because no export format is registered.");
                await ShowExportErrorAsync(LocalizationService.Current.Get(
                    TextKeys.FailedToExportCatalogNoExportFormatCheckPluginSettings));
                return;
            }

            var options = BuildExportPickerOptions(
                filters,
                formats,
                LocalizationService.Current.Get(TextKeys.ExportCatalog),
                window.LoadAppOptions().LastExportFormatId);
            var result = await window.StorageProvider.SaveFilePickerWithResultAsync(options);
            var targetPath = result.File?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return;
            }

            window.logger.LogInformation("Exporting catalog ({Extension}).", Path.GetExtension(targetPath));
            try
            {
                var selectedIndex = result.SelectedFileType is { } fileType ? filters.IndexOf(fileType) : -1;
                var tags = ((TagDocumentRepository)window.repositoryManager.For<TagDocument>()).GetOrdered();
                var catalogId = CatalogSaveHostApi.GetCatalogId(window.openCatalogState);
                var catalogMetadata = CatalogSaveHostApi.CollectCatalogMetadata(window.pluginManager, catalogId);
                var scopeItems = CatalogScopeDataService.Collect(
                    window.virtualCollectionRepository.GetOrdered(),
                    window.statusVariantRepository.GetOrdered(),
                    tags,
                    window.pluginManager.GetCapabilities<ICatalogAuxiliaryDataProvider>());
                var source = new CatalogWriteSource(window.openCatalogState, tags, catalogMetadata,
                    CatalogSaveHostApi.GetCatalogSecretPropertyNames(window.pluginManager));
                var exportedFormatId = await new CatalogSaveService(manager).SaveRepositoryAsync(
                    targetPath, selectedIndex >= 0 ? formats[selectedIndex].FormatId : null, source, scopeItems,
                    preview => ConfirmSaveDataLossAsync(preview),
                    ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null, forExport: true,
                    sourceMetadata: window.openCatalogState.FormatMetadata);
                if (exportedFormatId is null)
                    return;

                var appOptions = window.LoadAppOptions();
                appOptions.LastExportFormatId = exportedFormatId;
                window.SaveAppOptions(appOptions);

                window.logger.LogInformation("Exported catalog ({Extension}).", Path.GetExtension(targetPath));
                vm.ShowTransientStatus(LocalizationService.Current.Format(TextKeys.ExportedCatalogTo,
                    Path.GetFileName(targetPath)));
            }
            catch (CatalogSaveStagingException ex) when (ex.DestinationError is { } destinationError)
            {
                window.logger.LogError(destinationError, "Catalog export could not write to {Destination}.", targetPath);
                window.logger.LogError(ex, "Catalog export could not stage an administrator retry for {Destination}.",
                    targetPath);
                var message = FormatExportWriteError(targetPath, destinationError);
                var retry = LocalizationService.Current.Format(TextKeys.FailedToExportCatalogStagingDetails,
                    ex.DirectoryPath, LocalizationService.Current.DescribeException(ex.GetBaseException()));
                await ShowExportErrorAsync($"{message}{Environment.NewLine}{Environment.NewLine}{retry}",
                    destinationError, ex);
            }
            catch (CatalogSaveIOException ex)
            {
                window.logger.LogError(ex, "Catalog export could not write to {Destination}.", targetPath);
                await ShowExportErrorAsync(FormatExportWriteError(targetPath, ex), ex);
            }
            catch (Exception ex)
            {
                window.logger.LogError(ex, "Catalog export failed for {Destination}.", targetPath);
                await ShowExportErrorAsync(LocalizationService.Current.Format(TextKeys.FailedToExportCatalog,
                    DescribeCatalogFileFailure(ex) ?? LocalizationService.Current.DescribeException(ex)), ex);
            }
        }

        private static string FormatExportWriteError(string targetPath, IOException error)
        {
            var cause = error.GetBaseException();
            var localization = LocalizationService.Current;
            var message = localization.Format(TextKeys.FailedToExportCatalogWriteDetails, targetPath, localization.DescribeException(cause));
            if (cause is UnauthorizedAccessException && OperatingSystem.IsWindows() &&
                WindowsProcessIntegrity.IsBelowMedium())
            {
                message += Environment.NewLine + Environment.NewLine +
                           localization.Get(TextKeys.FailedToExportCatalogLowIntegrity);
            }

            return message;
        }

        private Task ShowExportErrorAsync(string message, params Exception[] failures)
        {
            try
            {
                var stderr = exportErrorWriter.Value;
                stderr.WriteLine(message);
                foreach (var failure in failures)
                    stderr.WriteLine(failure);
            }
            catch (IOException)
            {
                // A disconnected console or redirected pipe must not suppress the dialog.
            }

            return QuestionDialog.AskAsync(
                LocalizationService.Current.Get(TextKeys.ExportCatalog), message, QuestionButtons.Ok, icon: QuestionIcon.Error);
        }

        private static async Task<bool> ConfirmSaveDataLossAsync(CatalogSavePreview preview)
        {
            var (title, question, buttons, details) = BuildSaveDataLossQuestion(preview);
            var result = await QuestionDialog.AskAsync(title, question, buttons, details, QuestionIcon.Warning);
            return result == QuestionResult.Save;
        }

        public async Task<UnsavedChangesDecision> ShowUnsavedChangesPromptAsync(string questionKey)
        {
            var localization = LocalizationService.Current;
            var result = await QuestionDialog.AskAsync(
                localization.Get(AppUiKeys.UnsavedChanges), localization.Get(questionKey), QuestionButtons.YesNoCancel, icon: QuestionIcon.Warning);
            return result switch
            {
                QuestionResult.Yes => UnsavedChangesDecision.Save,
                QuestionResult.No => UnsavedChangesDecision.Discard,
                _ => UnsavedChangesDecision.Cancel
            };
        }

        public Task LoadAsync(string localPath)
        {
            if (LoadTask is { IsCompleted: false } loading) return loading;
            return LoadTask = LoadCatalogAsync(localPath);
        }

        private async Task LoadCatalogAsync(string localPath)
        {
            if (window.DataContext is not MainWindowViewModel vm) return;
            var extension = Path.GetExtension(localPath);
            window.logger.LogInformation("Opening catalog ({Extension}).", extension);
            var previousStatus = vm.BeginCatalogLoad();
            var progress = new Progress<int>(vm.ReportCatalogLoadProgress);
            MainWindowViewModel? reloadedViewModel = null;
            IReadOnlyList<CatalogRecord> imported = [];
            var nativeJsonPropertyFallbackCount = 0;
            var malformedTypedProperties = new HashSet<string>(StringComparer.Ordinal);
            // Import hooks reach plugin storage through the open-catalog state, so the repository and path must
            // be visible before the load callback runs. Update them on the UI thread to keep plugin event
            // handlers, which refresh decorations, off the worker thread.
            var previousCatalogPath = window.openCatalogState.Path;
            var previousCatalogPassword = CatalogPropertyProtection.CatalogPassword;
            var hasLockedProperties = false;
            CatalogFormatMetadata? loadedMetadata = null;
            IReadOnlyDictionary<string, JsonElement> loadedSections = new Dictionary<string, JsonElement>();
            window.openCatalogState.Path = localPath;
            window.openCatalogState.Attach(window.catalogRepository);
            var loaded = false;
            try
            {
                reloadedViewModel = await CatalogScopeLifecycle.LoadAndResetForDifferentCatalogAsync(
                    () => new CatalogLoadService(window.fileFormatManager).LoadWithFormatAsync(localPath, (payload, formatId, importProgress) =>
                    {
                        loadedMetadata = CatalogFormatMetadata.Capture(payload, formatId);
                        if (payload is CatalogFileImport fileImport)
                        {
                            loadedSections = fileImport.Sections;
                        }
                        var entries = CatalogImport.ReplaceContents(window.repositoryManager, payload, formatId,
                            () => nativeJsonPropertyFallbackCount++, importProgress, beforeReplace: documents =>
                            {
                                var protectedProperties = GetProtectedProperties(documents);
                                var password = CatalogPropertyProtection.DefaultPassword;
                                if (!CatalogPropertyProtection.CanUnlock(protectedProperties, password))
                                {
                                    password = Dispatcher.UIThread.InvokeAsync(() =>
                                        window.RequestCatalogPasswordAsync(protectedProperties, null)).GetAwaiter().GetResult();
                                }

                                CatalogPropertyProtection.CatalogPassword = password;
                                hasLockedProperties = protectedProperties.Length > 0 && password is null;
                            }, afterCommit: window.openCatalogState.AdvanceGeneration,
                            reportMalformedTypedProperty: key => malformedTypedProperties.Add(key));

                        // Capture entries for plugin import hooks after the new catalog becomes active.
                        var byId = entries
                            .GroupBy(static entry => entry.Id, StringComparer.Ordinal)
                            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
                        imported = entries.Select(entry => CatalogRecordProjection.Read(entry) with
                        {
                            Path = CatalogEntryProjection.BuildPath(entry, byId)
                        }).ToArray();
                        importProgress.Report(90);
                        return new MainWindowViewModel(window.repositoryManager);
                    }, progress),
                    previousCatalogPath,
                    localPath,
                    window.virtualCollectionRepository);
                reloadedViewModel.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
                reloadedViewModel.RefreshPluginModalServices(ServiceProvider.Resolve<ModalExtensionManager>());
                reloadedViewModel.RefreshCatalogFeatureServices(ServiceProvider.Resolve<CatalogFeatureExtensionManager>());
                App.RefreshMediaServices(reloadedViewModel);
                var options = window.LoadAppOptions();
                reloadedViewModel.ApplySessionState((BrowserViewMode)options.Browser.ViewMode, options.Browser.SortMode, options.IsStatusBarVisible,
                    options.Browser.SortDescending);
                reloadedViewModel.ApplyDetailsColumnSettings(options.Browser.DetailsColumns);
                reloadedViewModel.CurrentCatalogPath = localPath;
                reloadedViewModel.HasLockedCatalogProperties = hasLockedProperties;
                CatalogPropertyProtection.NextSavePassword = null;
                window.sessionState.SaveCatalogPath(localPath);
                window.SaveAppOptions(options);
                reloadedViewModel.CompleteOpenCatalog();
                reloadedViewModel.AttachOpenCatalogState(window.openCatalogState, ServiceProvider.Resolve<CatalogServiceHost>());
                window.openCatalogState.FormatMetadata = loadedMetadata;
                window.DataContext = reloadedViewModel;
                reloadedViewModel = null; // Ownership passes to the window.
                loaded = true;
                var outcome = await ServiceProvider.Resolve<CatalogImportExtensionManager>()
                    .RunAsync(imported, loadedSections, CatalogSaveHostApi.GetCatalogId(window.openCatalogState),
                        TimeSpan.FromSeconds(30));
                if (outcome.Warnings.Count > 0 && window.DataContext is MainWindowViewModel activeCatalog)
                {
                    activeCatalog.StatusText = LocalizationService.Current.Format(AppUiKeys.PluginImportWarnings,
                        string.Join("; ", outcome.Warnings));
                }

                await App.SynchronizeLiveSourcesAsync(window.pluginManager);
                window.openCatalogState.NotifyDocumentsReplaced((source, exception) =>
                    window.logger.LogError(exception, "Catalog change notification failed for {Subscriber}.", source.FullName));
                window.logger.LogInformation("Opened catalog ({Extension}) with {ImportWarningCount} plugin import warnings, {FallbackCount} property fallbacks and {MalformedTypedPropertyCount} malformed typed properties.",
                    extension, outcome.Warnings.Count, nativeJsonPropertyFallbackCount, malformedTypedProperties.Count);
                if (nativeJsonPropertyFallbackCount > 0)
                {
                    var localization = LocalizationService.Current;
                    await QuestionDialog.AskAsync(
                        localization.Get(TextKeys.OpenCatalog),
                        localization.Format(AppUiKeys.NativeJsonPropertiesImportedAsText, nativeJsonPropertyFallbackCount),
                        QuestionButtons.Ok, icon: QuestionIcon.Warning);
                }
                if (malformedTypedProperties.Count > 0)
                {
                    var localization = LocalizationService.Current;
                    var keys = string.Join(", ", malformedTypedProperties.OrderBy(key => key, StringComparer.Ordinal));
                    await QuestionDialog.AskAsync(
                        localization.Get(TextKeys.OpenCatalog),
                        localization.Format(AppUiKeys.MalformedTypedPropertiesPreserved, keys),
                        QuestionButtons.Ok, icon: QuestionIcon.Warning);
                }
            }
            catch (OperationCanceledException)
            {
                vm.StatusText = previousStatus;
                window.logger.LogInformation("Catalog open was canceled ({Extension}).", extension);
                throw;
            }
            catch (Exception exception)
            {
                window.logger.LogError("Catalog open failed ({Extension}): {Details}",
                    extension, SecretSanitizer.Sanitize(exception.ToString()));
                throw;
            }
            finally
            {
                if (!loaded)
                {
                    CatalogPropertyProtection.CatalogPassword = previousCatalogPassword;
                    window.openCatalogState.Path = previousCatalogPath;
                }

                reloadedViewModel?.Dispose();
                vm.EndCatalogLoad();
            }
        }
    }
}
