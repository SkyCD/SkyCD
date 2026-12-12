using System;
using System.Collections;
using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Progress;

/// <summary>Displays an observable log, with caller-provided row bindings and actions.</summary>
public sealed partial class OperationLogViewer : UserControl
{
    public static readonly StyledProperty<string?> HeaderProperty =
        AvaloniaProperty.Register<OperationLogViewer, string?>(nameof(Header));

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<OperationLogViewer, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<OperationLogViewer, IDataTemplate?>(nameof(ItemTemplate));

    public static readonly StyledProperty<Func<string>?> CopyTextProviderProperty =
        AvaloniaProperty.Register<OperationLogViewer, Func<string>?>(nameof(CopyTextProvider));

    public static readonly StyledProperty<ICommand?> ClearCommandProperty =
        AvaloniaProperty.Register<OperationLogViewer, ICommand?>(nameof(ClearCommand));

    private INotifyCollectionChanged? observedEntries;
    private bool scrollPending;

    public OperationLogViewer() => InitializeComponent();

    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Log entries. Update observable collections on the UI thread to keep the view current.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Template for the caller’s entries. Use <see cref="OperationLogRow"/> for the shared row layout.</summary>
    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>Returns the text to copy, including any details omitted from the visible rows.</summary>
    public Func<string>? CopyTextProvider
    {
        get => GetValue(CopyTextProviderProperty);
        set => SetValue(CopyTextProviderProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ObserveEntries(ItemsSource as INotifyCollectionChanged);
        RequestScrollToEnd();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ObserveEntries(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty && this.IsAttachedToVisualTree())
        {
            ObserveEntries(ItemsSource as INotifyCollectionChanged);
            RequestScrollToEnd();
        }
    }

    private void ObserveEntries(INotifyCollectionChanged? entries)
    {
        if (observedEntries is not null)
        {
            observedEntries.CollectionChanged -= OnEntriesChanged;
        }

        observedEntries = entries;
        if (observedEntries is not null)
        {
            observedEntries.CollectionChanged += OnEntriesChanged;
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RequestScrollToEnd();

    private void RequestScrollToEnd()
    {
        if (scrollPending)
        {
            return;
        }

        // A producer can add a batch of entries. Scroll once, after layout.
        scrollPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            scrollPending = false;
            if (this.IsAttachedToVisualTree())
            {
                LogScrollViewer.ScrollToEnd();
            }
        }, DispatcherPriority.Background);
    }

    private async void OnCopyLogClicked(object? sender, RoutedEventArgs e)
    {
        var text = CopyTextProvider?.Invoke();
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (!string.IsNullOrEmpty(text) && clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
