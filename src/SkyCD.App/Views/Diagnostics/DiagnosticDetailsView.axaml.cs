using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace SkyCD.App.Views;

internal sealed partial class DiagnosticDetailsView : UserControl
{
    internal DiagnosticDetailsView(string name, IEnumerable<DiagnosticDetail> details, bool selectRows = false)
    {
        InitializeComponent();
        var template = new FuncDataTemplate<DiagnosticDetail>((detail, _) => CreateRow(detail, selectRows));
        if (selectRows)
        {
            var list = new ListBox
            {
                Classes = { "details" },
                ItemsSource = details,
                ItemTemplate = template,
                SelectionMode = SelectionMode.Multiple
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list, name);
            DetailsHost.Content = list;
        }
        else
        {
            var scroll = new ScrollViewer
            {
                Focusable = true,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new ItemsControl { ItemsSource = details, ItemTemplate = template }
            };
            AutomationProperties.SetName(scroll, name);
            DetailsHost.Content = scroll;
        }
    }

    private static Grid CreateRow(DiagnosticDetail detail, bool selectRows)
    {
        var label = new TextBlock
        {
            Text = detail.Label,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        TextBlock value = selectRows ? new TextBlock() : new SelectableTextBlock();
        value.Text = detail.Value;
        value.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLabeledBy(value, label);
        Grid.SetColumn(value, 1);

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,2*"),
            Children = { label, value }
        };
        row[!Grid.ColumnSpacingProperty] = new DynamicResourceExtension("SkySpaceMd");
        row[!MarginProperty] = new DynamicResourceExtension("SkyInsetXs");
        return row;
    }
}
