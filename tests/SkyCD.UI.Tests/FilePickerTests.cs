using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class FilePickerTests
{
    [AvaloniaFact]
    public void TypedPathMustBeAnExistingFileBeforeSubmitting()
    {
        using var workspace = new TestWorkspace();
        var file = workspace.CreateFile("example.txt", "Example");
        var submissions = 0;
        var picker = new FilePicker { Label = "File", SubmitPathCommand = new RelayCommand(() => submissions++) };
        var window = new Window { Content = picker };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var editor = picker.FindControl<TextBox>("PathEditor")!;
            Assert.True(picker.FocusPath());
            foreach (var invalidPath in new[] { "", workspace.Root, "example.txt", Path.Combine(workspace.Root, "missing.txt") })
            {
                editor.Text = invalidPath;
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Assert.Equal(0, submissions);
                Assert.Equal(LocalizationService.Current.Get(UiKeys.FilePickerRequired), picker.ValidationFeedback);
            }

            editor.Text = file;
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(1, submissions);
            Assert.Equal(file, picker.FilePath);
            Assert.Null(picker.ValidationFeedback);

            editor.Text = workspace.Root;
            Assert.True(picker.FindControl<Button>("BrowseButton")!.Focus());
            Assert.NotNull(picker.ValidationFeedback);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BrowseUsesTheOpenFileDialogAndKeepsTheTwoWayBinding()
    {
        using var workspace = new TestWorkspace();
        var prior = workspace.CreateFile("prior.txt", "Prior");
        var selected = workspace.CreateFile("selected.txt", "Selected");
        var value = new TextBox { Text = prior };
        var filters = new[] { new FilePickerFileType("Text") { Patterns = ["*.txt"] } };
        var picker = new FilePicker { PickerTitle = "Select a file", FileTypeFilter = filters };
        picker.Bind(FilePicker.FilePathProperty, new Binding(nameof(TextBox.Text)) { Source = value });
        var window = new Window { Content = picker };
        var fileDisposed = false;
        var file = CreateProxy<IStorageFile>((method, _) => method.Name switch
        {
            "get_Path" => new Uri(selected),
            "Dispose" => DisposeFile(),
            _ => throw new NotSupportedException(method.Name)
        });

        var result = new TaskCompletionSource<IReadOnlyList<IStorageFile>>();
        FilePickerOpenOptions? options = null;
        var provider = CreateProxy<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanOpen" => true,
            "TryGetFolderFromPathAsync" => Task.FromResult<IStorageFolder?>(null),
            "OpenFilePickerAsync" => Open((FilePickerOpenOptions)args![0]!),
            _ => throw new NotSupportedException(method.Name)
        });
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, provider);

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var browse = picker.FindControl<Button>("BrowseButton")!;
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.IsEnabled);
            Assert.False(browse.IsEffectivelyEnabled);
            Assert.Equal(prior, value.Text);
            Assert.NotNull(options);
            Assert.Equal("Select a file", options.Title);
            Assert.False(options.AllowMultiple);
            Assert.Same(filters, options.FileTypeFilter);

            result.SetResult([]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsEnabled);
            Assert.Equal(prior, value.Text);

            result = new TaskCompletionSource<IReadOnlyList<IStorageFile>>();
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.IsEnabled);
            result.SetResult([file]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsEnabled);
            Assert.Equal(selected, picker.FilePath);
            Assert.Equal(selected, value.Text);
            Assert.True(fileDisposed);
        }
        finally
        {
            window.Close();
        }

        Task<IReadOnlyList<IStorageFile>> Open(FilePickerOpenOptions request)
        {
            options = request;
            return result.Task;
        }

        object? DisposeFile()
        {
            fileDisposed = true;
            return null;
        }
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
}
