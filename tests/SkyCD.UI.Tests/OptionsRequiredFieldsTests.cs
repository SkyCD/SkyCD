using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsRequiredFieldsTests
{
    [AvaloniaFact]
    public void RequiredFieldsPageLoadsDefaultsAndCapturesInlineEdits()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields", 0);
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.True(model.ShowRequiredFieldsSection);
            var fallback = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyVisible && box.Text == "Description");
            fallback.Text = "Owner\nNotes";

            var rules = model.GetRequiredFieldRules();
            Assert.Equal(new[] { "Owner", "Notes" }, rules.Single(rule => rule.FileType == "*/*").Fields);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RequiredFieldErrorFollowsFocusAndClearsWhenLeavingThePage()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields", 0);
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var field = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyVisible && box.Text == "Description");
            var editor = Assert.IsType<StackPanel>(field.Parent);
            var callout = Assert.Single(editor.Children.OfType<Border>());
            var message = Assert.IsType<TextBlock>(callout.Child);
            Assert.False(callout.IsVisible);
            Assert.True(field.Focus());
            field.Text = "FullName";
            Dispatcher.UIThread.RunJobs();
            Assert.True(string.IsNullOrEmpty(message.Text));

            var nextField = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyVisible && box.Text == "*/*");
            Assert.True(nextField.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.False(string.IsNullOrEmpty(message.Text));
            Assert.True(callout.IsVisible);
            Assert.Contains("invalid", field.Classes);

            model.RestoreSettingCategory("custom-properties", 0);
            model.RestoreSettingCategory("required-fields", 0);
            Dispatcher.UIThread.RunJobs();
            Assert.All(model.RequiredFieldRows, row => Assert.Null(row.FieldNamesValidationMessage));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DuplicateRulesAndScanOwnedFieldsPreventSaving()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.AddRequiredFieldRuleCommand.Execute(null);
        var added = Assert.IsType<RequiredFieldRuleRow>(model.SelectedRequiredFieldRow);
        added.FileType = " VIDEO/* ";
        model.ConfirmCommand.Execute(null);
        Assert.False(model.DialogAccepted);
        Assert.True(model.ShowRequiredFieldsSection);
        Assert.True(model.ShowRequiredFieldError);

        added.FileType = "video/mp4";
        added.FieldNames = "FullName";
        model.ConfirmCommand.Execute(null);
        Assert.False(model.DialogAccepted);
        Assert.True(model.ShowRequiredFieldError);

        added.FieldNames = "Title\n Collection owner \nTITLE";
        model.ConfirmCommand.Execute(null);
        Assert.True(model.DialogAccepted);
        Assert.Equal(new[] { "Title", "Collection owner" }, model.GetRequiredFieldRules().Last().Fields);
    }
}
