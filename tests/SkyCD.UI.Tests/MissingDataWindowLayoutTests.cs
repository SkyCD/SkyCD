using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Wizards;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class MissingDataWindowLayoutTests
{
    [AvaloniaTheory]
    [InlineData(480, 360)]
    [InlineData(720, 520)]
    public void Wizard_KeepsNavigationBelowScrollableFileDetails(int width, int height)
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var catalog = (CatalogDocumentRepository)container.Resolve<RepositoryManager>().For<CatalogDocument>();
        using var store = MediaCacheStore.Create();
        var file = new CatalogDocument
        {
            Id = "missing-data-file",
            Name = new string('W', 180) + ".txt",
            Type = CatalogDocumentType.File
        };
        catalog.Save(file.Id, file);
        var rules = new RequiredFieldRules([
            new() { FileType = "*/*", Fields = Enumerable.Range(1, 16).Select(i => $"Field {i}").ToList() }
        ]);
        var window = new MissingDataWindow([file], new MissingDataEditor(catalog, store, rules), null)
        {
            Width = width,
            Height = height
        };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = window.FindControl<Button>("NextButton")!;
            var close = window.FindControl<Button>("CloseButton")!;
            var navigation = window.FindControl<Border>("NavigationBar")!;
            var branding = window.FindControl<WizardBrandPanel>("BrandPanel")!;
            var page = window.FindControl<ScrollViewer>("PageScroll")!;
            var navigationTop = navigation.Bounds.Top;

            Assert.Equal(LocalizationService.Current.Get(UiKeys.Cancel), close.Content);
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(file.Name, window.FindControl<TextBlock>("Heading")!.Text);
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Close), close.Content);
            Assert.True(branding.Bounds.Width > 0);
            Assert.True(page.Bounds.Left >= branding.Bounds.Right);
            Assert.Equal(navigationTop, navigation.Bounds.Top);
            Assert.True(page.Bounds.Bottom <= navigation.Bounds.Top);
            Assert.True(page.Extent.Height > page.Viewport.Height);
            Assert.True(close.TranslatePoint(new Point(close.Bounds.Width, 0), window)!.Value.X <= width);
        }
        finally
        {
            window.Close();
        }
    }
}
