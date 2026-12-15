using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SkyCD.App.Icons;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private const double DragPreviewPointerOffset = 14;

    private void ShowSettingsDragPreview(double width, string label, string? iconPath = null)
    {
        SettingsDragPreview.Width = width;
        SettingsDragPreviewLabel.Text = label;
        SettingsDragPreviewIcon.Source = ToolbarIconResolver.Resolve(iconPath);
        SettingsDragPreviewIcon.IsVisible = SettingsDragPreviewIcon.Source is not null;
        SettingsDragPreview.IsVisible = true;
    }

    private void MoveSettingsDragPreview(PointerEventArgs e)
    {
        var position = e.GetPosition(SettingsDragOverlay);
        var bounds = SettingsDragOverlay.Bounds.Size;
        SettingsDragPreview.MaxWidth = bounds.Width;
        SettingsDragPreview.Measure(bounds);
        var size = SettingsDragPreview.DesiredSize;
        Canvas.SetLeft(SettingsDragPreview, Math.Clamp(position.X + DragPreviewPointerOffset, 0, Math.Max(0, bounds.Width - size.Width)));
        Canvas.SetTop(SettingsDragPreview, GetDragPreviewCoordinate(position.Y, size.Height, bounds.Height));
    }

    private static double GetDragPreviewCoordinate(double pointer, double previewSize, double availableSize)
    {
        var afterPointer = pointer + DragPreviewPointerOffset;
        var coordinate = afterPointer + previewSize <= availableSize
            ? afterPointer
            : pointer - DragPreviewPointerOffset - previewSize;
        return Math.Clamp(coordinate, 0, Math.Max(0, availableSize - previewSize));
    }

    private void HideSettingsDragPreview() => SettingsDragPreview.IsVisible = false;
}
