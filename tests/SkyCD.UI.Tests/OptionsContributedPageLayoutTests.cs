using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Views;
using SkyCD.Presentation.Catalog;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Localization;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #1340: plugin Options pages are configuration pages, so the Loans contacts manager
/// arrives through <see cref="IPluginConfigurationCapability"/> and the menu opens that page.
/// </summary>
public sealed class OptionsContributedPageLayoutTests
{
    [AvaloniaTheory]
    [InlineData(false, 1.0)]
    [InlineData(true, 2.0)]
    public void LoansEditor_ExposesEmptyHistoryAndNamesSavedLoanRows(bool dark, double scaling)
    {
        const string localizationNamespace = "plugins.feature.loans";
        using var workspace = new TestWorkspace();
        using var database = new CblDatabase("loan-editor", new DatabaseConfiguration { Directory = workspace.Root });
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        var entry = new CatalogDocument { Id = "entry", Name = "Fixture" };
        repository.Save(entry.Id, entry);
        var service = CatalogLoanService.Open(repository);
        var contacts = new ContactsDialogViewModel(service);
        contacts.AddContactCommand.Execute(null);
        contacts.ContactName = "Živilė Example";
        contacts.SaveContactCommand.Execute(null);
        var model = new LoanDialogViewModel(service, entry.Id, () => { });
        var localization = LocalizationService.Current;
        TranslationCatalogRegistration.Register(localization, localizationNamespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestUserConfigurationService.Instance, registry: registry)));
        var view = new LoanEditor { DataContext = model };
        var window = new Window
        {
            Width = 411,
            Height = 460,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Content = view
        };
        try
        {
            window.Show();
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);

            var history = view.FindControl<ListBox>("LoanHistoryList")!;
            var empty = view.FindControl<TextBlock>("EmptyLoanHistoryText")!;
            Assert.True(empty.IsEffectivelyVisible);
            Assert.Equal(LoansKeys.Text.Get(LoansKeys.NoLoanHistory), empty.Text);
            Assert.False(history.IsEffectivelyVisible);
            Assert.False(model.MarkReturnedCommand.CanExecute(null));

            var noteLabel = LoansKeys.Text.Get(LoansKeys.LoanNote);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), label =>
                label.IsEffectivelyVisible && label.Text == noteLabel);
            var fields = view.GetVisualDescendants().OfType<TextBox>().ToArray();
            var note = Assert.Single(fields, field => AutomationProperties.GetName(field) == noteLabel);
            Assert.Equal(noteLabel, ControlAutomationPeer.CreatePeerForElement(note).GetName());
            var dateHint = LoansKeys.Text.Get(LoansKeys.DateFormatHint);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), label =>
                label.IsEffectivelyVisible && label.Text == dateHint);
            foreach (var dateLabel in new[] { LoansKeys.LoanDateLabel, LoansKeys.LoanDueLabel })
            {
                var field = Assert.Single(fields, input => AutomationProperties.GetName(input) == LoansKeys.Text.Get(dateLabel));
                Assert.Equal(dateHint, ControlAutomationPeer.CreatePeerForElement(field).GetHelpText());
            }

            model.SelectedBorrower = Assert.Single(model.Borrowers);
            model.MarkLentCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(model.Error);
            Assert.False(empty.IsEffectivelyVisible);
            Assert.True(history.IsEffectivelyVisible);
            var loan = Assert.Single(model.History);
            var row = Assert.IsType<ListBoxItem>(history.ContainerFromItem(loan));
            Assert.Equal(loan.Summary, ControlAutomationPeer.CreatePeerForElement(row).GetName());
            history.SelectedItem = loan;
            Assert.True(model.MarkReturnedCommand.CanExecute(null));
        }
        finally
        {
            window.Close();
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task LoansContactsPage_RendersTheManagerAndAcceptsVerbatimSettings(double scaling)
    {
        using var workspace = new TestWorkspace();
        using var database = new CblDatabase("options-contacts", new DatabaseConfiguration { Directory = workspace.Root });
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        var catalog = new OpenCatalogState { Path = "test-catalog" };
        catalog.Attach(repository);

        var registry = new TestTranslationRegistry(key => LoansKeys.Text.Get(key), (key, args) => LoansKeys.Text.Format(key, args));
        var plugin = new LoansPlugin(TestUserConfigurationService.Instance, registry: registry);
        plugin.InitializeCatalogRepository(catalog);
        var capability = Assert.IsAssignableFrom<IPluginConfigurationCapability>(plugin);
        var configuration = Assert.Single(capability.Configurations);
        Assert.Equal("contacts", configuration.ConfigurationId);
        Assert.Equal(LoansKeys.Text.Get(LoansKeys.Contacts), configuration.Title);
        Assert.Equal(-30, configuration.Order);

        var current = new Dictionary<string, string?> { ["unrelated"] = "value" };
        using var page = await capability.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = configuration.ConfigurationId,
            CurrentSettings = current
        });
        var view = Assert.IsType<ContactsView>(page.Content);
        var contacts = Assert.IsType<ContactsDialogViewModel>(view.DataContext);
        var localizationNamespace = LoansKeys.Namespace;
        const string contactName = "Živilė Example — a deliberately long contact name for the catalog fixture";
        TranslationCatalogRegistration.Register(LocalizationService.Current, localizationNamespace, registry.Catalogs);
        var window = new Window { Width = 430, Height = 440, Content = view };
        try
        {
            window.Show();
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            var emptyHint = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(), label =>
                label.Text == LoansKeys.Text.Get(LoansKeys.ChooseContactHint));
            Assert.True(emptyHint.IsEffectivelyVisible);

            contacts.AddContactCommand.Execute(null);
            Assert.Empty(contacts.Error);
            Assert.Single(contacts.Contacts);
            Assert.False(emptyHint.IsEffectivelyVisible);

            contacts.ContactName = string.Empty;
            contacts.SaveContactCommand.Execute(null);
            Assert.Equal(LoansKeys.Text.Get(LoansKeys.ContactNameRequired),
                contacts.ContactNameValidationMessage);
            contacts.ContactName = contactName;
            Assert.Null(contacts.ContactNameValidationMessage);
            contacts.SaveContactCommand.Execute(null);
            Assert.Empty(contacts.Error);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);

            var list = view.FindControl<ListBox>("PART_ContactList")!;
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Assert.Equal(contactName, ControlAutomationPeer.CreatePeerForElement(row).GetName());
            var fields = view.GetVisualDescendants().OfType<TextBox>().ToArray();
            Assert.Equal(6, fields.Length);
            Assert.All(fields, field =>
                Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(field).GetName())));
            var nameField = Assert.Single(fields, field => field.Text == contactName);
            Assert.Equal(LoansKeys.Text.Get(LoansKeys.ContactName),
                ControlAutomationPeer.CreatePeerForElement(nameField).GetName());

            contacts.ContactDisplayName = "Original display name";
            var displayNameField = Assert.Single(fields, field => field.Text == contacts.ContactDisplayName);
            displayNameField.SetCurrentValue(TextBox.TextProperty, "Edited display name");
            Assert.Equal("Edited display name", contacts.ContactDisplayName);

            var labeledNameField = Assert.IsType<LabeledTextBox>(nameField);
            Assert.True(nameField.Focus());
            nameField.SetCurrentValue(TextBox.TextProperty, string.Empty);
            Assert.True(displayNameField.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LoansKeys.Text.Get(LoansKeys.ContactNameRequired), labeledNameField.Tooltip);
            Assert.Equal(LabeledTextBoxState.Error, labeledNameField.State);
            nameField.SetCurrentValue(TextBox.TextProperty, contactName);
            Assert.Equal(LabeledTextBoxState.Normal, labeledNameField.State);

            contacts.ContactAddress = "First line\nSecond line";
            var addressField = Assert.Single(fields, field => field.Text == contacts.ContactAddress);
            Assert.True(addressField.AcceptsReturn);
            Assert.Equal(TextWrapping.Wrap, addressField.TextWrapping);
            contacts.AddContactMethodCommand.Execute(null);
            contacts.AddContactMethodCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var methodsGrid = Assert.IsType<SkyGrid>(view.FindControl<SkyGrid>("ContactMethodsGrid"));
            var methodSelectors = methodsGrid.GetVisualDescendants().OfType<ComboBox>().ToArray();
            Assert.Equal(2, methodSelectors.Length);
            Assert.All(methodSelectors, selector => Assert.True(selector.IsEditable));
            methodSelectors[0].SelectedItem = "Signal";
            Assert.Equal("Signal", contacts.ContactMethods[0].Type);
            methodSelectors[1].Text = "Custom chat";
            Assert.Equal("Custom chat", contacts.ContactMethods[1].Type);
            contacts.ContactMethods[0].RemoveCommand.Execute(null);
            Assert.Single(contacts.ContactMethods);

            var tabs = Assert.Single(view.GetVisualDescendants().OfType<TabControl>());
            tabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), label =>
                label.IsEffectivelyVisible && label.Text == LoansKeys.Text.Get(LoansKeys.NoLentItems));
        }
        finally
        {
            window.Close();
            LocalizationService.Current.Unregister(localizationNamespace);
        }

        var result = await page.AcceptAsync();

        Assert.True(result.Success);
        Assert.Same(current, result.Settings);
    }

    [AvaloniaFact]
    public async Task LoansContactsMenu_OpensTheConfigurationPage()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new ConfigurationNavigation();
        var factory = new DiscoveredPluginFactory(resolveUserConfigurationService: pluginId =>
        {
            Assert.Equal("skycd.loans", pluginId);
            return service;
        });
        var plugin = factory.BuildFromAssembly(typeof(LoansPlugin).Assembly);
        var menu = Assert.Single(plugin.Capabilities.OfType<IMenuPluginCapability>());
        var capability = Assert.IsAssignableFrom<IPluginConfigurationCapability>(menu);
        var page = Assert.Single(capability.Configurations);

        await menu.ExecuteMenuCommandAsync("skycd.loans.contacts", new MenuCommandContext(), cancellation.Token);

        Assert.Equal("contacts", page.ConfigurationId);
        Assert.Equal(page.ConfigurationId, service.PageId);
        Assert.Equal(cancellation.Token, service.CancellationToken);
    }

    private sealed class ConfigurationNavigation : IUserConfigurationService
    {
        public string? PageId { get; private set; }
        public CancellationToken CancellationToken { get; private set; }

        public Task OpenPageAsync(string pageId, CancellationToken cancellationToken = default)
        {
            PageId = pageId;
            CancellationToken = cancellationToken;
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task UnsupportedConfigurationId_ReportsAnInlineError()
    {
        var plugin = new LoansPlugin(TestUserConfigurationService.Instance);

        using var page = await plugin.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = "missing"
        });
        var result = await page.AcceptAsync();

        Assert.False(result.Success);
        Assert.Contains("missing", result.Error);
    }
}
