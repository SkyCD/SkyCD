using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Couchbase.Lite;
using SkyCD.Couchbase.Attributes;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Options;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.Loans.Import;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Views;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Dialogs;
using SkyCD.UI.Localization;
using YamlDotNet.Serialization;
using CatalogQuestionDialog = SkyCD.UI.Dialogs.QuestionDialog;

namespace SkyCD.Plugin.Feature.Loans;

/// <summary>
/// First-party catalog feature plugin that tracks item loans and borrowers. The storage, service, view
/// models, views and localization live in this assembly; the host only renders the contributions.
/// </summary>
public sealed class LoansPlugin : IPluginCapability, ICatalogRepositoryConsumer, ICatalogFeaturePluginCapability,
    ICatalogAuxiliaryDataProvider, ICatalogImportPluginCapability, ICatalogLifecyclePluginCapability,
    IMenuPluginCapability, IPluginConfigurationCapability, IOptionsNavigationConsumer, ILocalizationPluginCapability,
    IHostDialogConsumer
{
    private const string LendCommandId = "skycd.loans.lend";
    private const string ReturnCommandId = "skycd.loans.return";
    private const string EditCommandId = "skycd.loans.edit";
    private const string HistoryCommandId = "skycd.loans.history";
    private const string ContactsCommandId = "skycd.loans.contacts";
    private const string ContactsPageId = "contacts";
    private const string DetailsTabKey = "skycd.loans.details";
    private const string EntryIdProperty = "EntryId";

    private readonly Dictionary<string, (string Borrower, bool Overdue)> activeLoans = new(StringComparer.Ordinal);
    private ICatalogRepositoryProvider? provider;
    private IHostDialogApi? dialogApi;
    private Func<string, Task>? openConfigurationAsync;
    private CatalogDocumentRepository? cachedRepository;
    private CatalogLoanService? cachedService;

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    /// <inheritdoc />
    public void InitializeCatalogRepository(ICatalogRepositoryProvider catalogProvider)
    {
        ArgumentNullException.ThrowIfNull(catalogProvider);
        provider = catalogProvider;
        catalogProvider.Changed += OnCatalogChanged;
    }

    /// <inheritdoc />
    public void InitializeOptionsNavigation(Func<string, Task> openConfiguration) =>
        openConfigurationAsync = openConfiguration;

    /// <inheritdoc />
    public void InitializeDialogApi(IHostDialogApi api) =>
        dialogApi = api ?? throw new ArgumentNullException(nameof(api));

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(ContactsPageId, LocalizationService.Current.Get(LoansKeys.Contacts), Order: -30)];

    /// <inheritdoc />
    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.ConfigurationId.Equals(ContactsPageId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new PluginConfigurationPage(
                () => new TextBlock
                {
                    Text = $"Unsupported configuration '{request.ConfigurationId}'.",
                    TextWrapping = TextWrapping.Wrap
                },
                _ => Task.FromResult(new PluginConfigurationResult
                {
                    Success = false,
                    Error = $"Unsupported configuration '{request.ConfigurationId}'."
                })));
        }

        return Task.FromResult(new PluginConfigurationPage(
            () => Service() is { } service
                ? new ContactsView { DataContext = new ContactsDialogViewModel(service, Invalidate, dialogApi) }
                : new TextBlock
                {
                    Text = LocalizationService.Current.Get(LoansKeys.ContactsRequireCatalog),
                    TextWrapping = TextWrapping.Wrap
                },
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

    private Task OpenContactsAsync() => openConfigurationAsync?.Invoke(ContactsPageId) ?? Task.CompletedTask;

    /// <inheritdoc />
    public void OnCatalogLifecycle(CatalogLifecycle lifecycle, string? catalogPath)
    {
        if (lifecycle is CatalogLifecycle.Opened or CatalogLifecycle.Changed)
        {
            SeedStatusVariant();
        }

        Invalidate();
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogEntry> entries)
    {
        RefreshActiveLoans();
        return activeLoans.Count == 0
            ? []
            : [.. entries.Where(entry => activeLoans.ContainsKey(entry.Id)).Select(entry =>
            {
                var state = activeLoans[entry.Id];
                return new EntryDecoration(
                    entry.Id,
                    LocalizationService.Current.Get(state.Overdue ? LoansKeys.LoanOverdueBadge : LoansKeys.LoanBadge),
                    "↗",
                    state.Borrower,
                    state.Overdue);
            })];
    }

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            "skycd.loans.lentTo",
            LocalizationService.Current.Get(LoansKeys.LentTo),
            55,
            entry => activeLoans.TryGetValue(entry.Id, out var state) ? state.Borrower : null)
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        RefreshActiveLoans();
        string? Borrower(string entryId) =>
            activeLoans.TryGetValue(entryId, out var state) ? state.Borrower : null;
        return
        [
            new(
                "skycd.loans.active",
                LocalizationService.Current.Get(LoansKeys.ActiveLoans),
                entry => activeLoans.ContainsKey(entry.Id)),
            new(
                "skycd.loans.overdue",
                LocalizationService.Current.Get(LoansKeys.OverdueLoans),
                entry => activeLoans.TryGetValue(entry.Id, out var state) && state.Overdue),
            new(
                "skycd.loans.borrower",
                LocalizationService.Current.Get(LoansKeys.Borrower),
                entry => Borrower(entry.Id) is not null,
                entry => Borrower(entry.Id))
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() =>
    [
        new(LendCommandId, LocalizationService.Current.Get(LoansKeys.MarkLent), 50) { AppliesTo = IsLendable },
        new(ReturnCommandId, LocalizationService.Current.Get(LoansKeys.MarkReturned), 51) { AppliesTo = HasActiveLoan },
        new(EditCommandId, LocalizationService.Current.Get(LoansKeys.EditLending), 52) { AppliesTo = HasActiveLoan },
        new(HistoryCommandId, LocalizationService.Current.Get(LoansKeys.LoanHistory), 53)
    ];

    public IReadOnlyList<ToolbarContribution> GetToolbars() =>
    [
        new("skycd.loans.lending", LocalizationService.Current.Get(LoansKeys.Lending), 50,
        [
            new(LendCommandId, ToolbarIconKeys.AddItem) { Label = LocalizationService.Current.Get(LoansKeys.ToolbarLend) },
            new(ReturnCommandId, ToolbarIconKeys.Undo) { Label = LocalizationService.Current.Get(LoansKeys.ToolbarReturn) },
            new(EditCommandId, ToolbarIconKeys.Properties) { Label = LocalizationService.Current.Get(LoansKeys.ToolbarEdit) }
        ])
    ];

    private static bool IsLendable(CatalogEntry entry) => entry.Kind is CatalogEntryKind.Media or CatalogEntryKind.Volume;

    private bool HasActiveLoan(CatalogEntry entry) =>
        IsLendable(entry) && Service()?.GetHistory(entry.Id).Any(loan => loan.IsActive) == true;

    /// <inheritdoc />
    public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogEntry entry)
    {
        if (Service() is not { } service)
        {
            return [];
        }

        return
        [
            new(
                DetailsTabKey,
                LocalizationService.Current.Get(LoansKeys.Loans),
                10,
                () => new EntryDetailsTab(() =>
                {
                    var editor = new LoanDialogViewModel(service, entry.Id, Invalidate, OpenContactsAsync);
                    return new LoanEditor { DataContext = editor };
                }))
        ];
    }

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogEntry entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    public async Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogEntry> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || Service() is not { } service)
        {
            return false;
        }

        if (commandId == HistoryCommandId)
        {
            DetailsTabRequested?.Invoke(this, new EntryDetailsTabRequestEventArgs(entries[0].Id, DetailsTabKey));
            return false;
        }

        if (commandId is not (LendCommandId or ReturnCommandId or EditCommandId)
            || !entries.All(IsLendable)
            || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
        {
            return false;
        }

        var localization = LocalizationService.Current;
        if (commandId == ReturnCommandId)
        {
            var title = localization.Get(LoansKeys.MarkReturned);
            return await ReturnSelectedAsync(
                service,
                entries,
                () => QuestionDialog.ShowAsync(owner, title, localization.Get(LoansKeys.ConfirmReturn)),
                () => CatalogQuestionDialog.AskAsync(owner, new QuestionRequest(
                    title, localization.Get(LoansKeys.NoActiveLoansToReturn), QuestionButtons.Ok)),
                cancellationToken);
        }

        var isEdit = commandId == EditCommandId;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var active = service.GetHistory(entry.Id).FirstOrDefault(loan => loan.IsActive);
            var title = localization.Get(isEdit ? LoansKeys.EditLending : LoansKeys.MarkLent);
            if (isEdit && active is null)
            {
                continue;
            }

            var window = new Window
            {
                Title = $"{title} — {entry.Name}",
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };
            var editor = new LoanDialogViewModel(service, entry.Id, () =>
            {
                Invalidate();
                window.Close(true);
            }, OpenContactsAsync, isPopup: true, editLoan: isEdit ? active : null);
            window.Content = new LoanEditor { DataContext = editor };
            if (!await window.ShowDialog<bool>(owner))
            {
                break;
            }
        }

        return false;
    }

    internal async Task<bool> ReturnSelectedAsync(CatalogLoanService service, IReadOnlyList<CatalogEntry> entries,
        Func<Task<bool>> confirmAsync, Func<Task> showNoActiveLoansAsync, CancellationToken cancellationToken = default)
    {
        var active = entries.Select(entry => service.GetHistory(entry.Id).FirstOrDefault(loan => loan.IsActive))
            .OfType<LoanDocument>().ToArray();
        if (active.Length == 0)
        {
            await showNoActiveLoansAsync();
            return false;
        }

        if (!await confirmAsync())
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        service.Return(active, DateOnly.FromDateTime(DateTime.Today));
        Invalidate();
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
    [
        new(LendCommandId, LocalizationService.Current.Get(LoansKeys.MarkLent), "Loans", 10),
        new(ReturnCommandId, LocalizationService.Current.Get(LoansKeys.MarkReturned), "Loans", 20),
        new(EditCommandId, LocalizationService.Current.Get(LoansKeys.EditLending), "Loans", 25),
        new(HistoryCommandId, LocalizationService.Current.Get(LoansKeys.LoanHistory), "Loans", 30),
        new(ContactsCommandId, LocalizationService.Current.Get(LoansKeys.ManageContacts), "Loans", 40)
    ];

    /// <inheritdoc />
    public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default)
    {
        if (commandId == ContactsCommandId)
        {
            await OpenContactsAsync().ConfigureAwait(false);
            return;
        }

        if (context.Properties?.GetValueOrDefault(EntryIdProperty) is not { Length: > 0 } entryId)
        {
            return;
        }

        await ExecuteEntryCommandAsync(commandId,
            new CatalogEntry(entryId, string.Empty, string.Empty, null, CatalogEntryKind.Other, 0,
                new Dictionary<string, string>()), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImportOutcome?> OnEntriesImportedAsync(IReadOnlyList<CatalogEntry> entries,
        CancellationToken cancellationToken = default)
    {
        if (Service() is not { } service || entries.Count == 0)
        {
            return null;
        }

        var documents = entries.Select(entry =>
        {
            var properties = new PropertiesCollection();
            foreach (var (key, value) in entry.Properties)
            {
                properties[key] = value;
            }

            return new CatalogDocument
            {
                Id = entry.Id,
                Name = entry.Name,
                ParentId = entry.ParentId,
                Size = entry.Size,
                Properties = properties
            };
        }).ToArray();

        return await Task.Run(() =>
        {
            var warnings = new ImportedLoanMapper(service).Import(documents);
            if (warnings.Count > 0)
            {
                Invalidate();
            }

            return new ImportOutcome(warnings, documents.Length);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<CatalogAuxiliaryDataGroup> GetAuxiliaryData()
    {
        if (Service() is not { } service)
        {
            return [];
        }

        var groups = new List<CatalogAuxiliaryDataGroup>();
        var activeLoans = service.GetActiveLoans(DateOnly.FromDateTime(DateTime.Today));
        if (activeLoans.Count > 0)
        {
            groups.Add(new CatalogAuxiliaryDataGroup(
                FileFormatDataLossCategories.Loans,
                "activeLoans",
                activeLoans.Count,
                Sample(activeLoans.Values.Select(static loan => loan.Borrower))));
        }

        var contacts = service.GetBorrowers();
        if (contacts.Count > 0)
        {
            groups.Add(new CatalogAuxiliaryDataGroup(
                FileFormatDataLossCategories.Borrowers,
                "contacts",
                contacts.Count,
                Sample(contacts.Select(static contact => contact.Name))));
        }

        return groups;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> GetTranslations() => Translations;

    private static string? Sample(IEnumerable<string> names)
    {
        var sample = names
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
        return sample.Count == 0 ? null : string.Join(", ", sample);
    }

    private static readonly Dictionary<string, string> English = new()
    {
        ["ui.Lending"] = "Lending",
        ["ui.ToolbarLend"] = "Lend",
        ["ui.ToolbarReturn"] = "Return",
        ["ui.ToolbarEdit"] = "Edit loan",
        ["ui.EditLending"] = "Edit lending info",
        ["ui.ConfirmReturn"] = "Mark the selected loans as returned?",
        ["ui.NoActiveLoansToReturn"] = "The selected items have no active loans to return.",
        ["ui.Loans"] = "Loans",
        ["ui.Borrower"] = "Borrower",
        ["ui.ManageBorrowers"] = "Manage borrowers…",
        ["ui.ContactsRequireCatalog"] = "Open a catalog to manage its contacts.",
        ["ui.LoanDateLabel"] = "Loan date",
        ["ui.LoanDueLabel"] = "Due date (optional)",
        ["ui.LoanNote"] = "Loan note (optional)",
        ["ui.DateFormatHint"] = "Date format: YYYY-MM-DD",
        ["ui.MarkLent"] = "Mark as lent",
        ["ui.MarkReturned"] = "Mark as returned",
        ["ui.LoanHistory"] = "Loan history",
        ["ui.NoLoanHistory"] = "No loan history for this item.",
        ["ui.LoanChangesSave"] = "Loan and borrower actions save immediately.",
        ["ui.LoanInvalidEdit"] = "Check the borrower, loan status, and dates before saving.",
        ["ui.ActiveLoans"] = "Active loans",
        ["ui.OverdueLoans"] = "Overdue loans",
        ["ui.LentTo"] = "Lent to",
        ["ui.LoanReturnedOn"] = "Returned {0}",
        ["ui.LoanDateValue"] = "Lent {0}",
        ["ui.LoanDueValue"] = "Due {0}",
        ["ui.LoanBadge"] = "Lent",
        ["ui.LoanOverdueBadge"] = "Overdue",
        ["ui.ContactLentItems"] = "Lent items",
        ["ui.NoLentItems"] = "No items are currently lent to this contact.",
        ["ui.ManageContacts"] = "Manage contacts",
        ["ui.Contacts"] = "Contacts",
        ["ui.ContactDetails"] = "Details",
        ["ui.ChooseContactHint"] = "Add or import a contact to get started, or select one from the list.",
        ["ui.ContactIdentity"] = "Identity",
        ["ui.ContactChannels"] = "Contact information",
        ["ui.ContactWork"] = "Work",
        ["ui.ContactMethodType"] = "Contact method type",
        ["ui.ContactMethodValue"] = "Contact method value",
        ["ui.AddContactMethod"] = "Add contact method",
        ["ui.RemoveContactMethod"] = "Remove contact method",
        ["ui.ContactDisplayName"] = "Display name",
        ["ui.ContactPhone"] = "Phone",
        ["ui.ContactFax"] = "Fax",
        ["ui.ContactEmail"] = "E-mail",
        ["ui.ContactWebPage"] = "Web page",
        ["ui.ContactMessenger"] = "Messenger",
        ["ui.ContactAddress"] = "Address",
        ["ui.ContactCompany"] = "Company",
        ["ui.ContactPosition"] = "Position",
        ["ui.NewContact"] = "New contact",
        ["ui.DeleteContact"] = "Delete contact",
        ["ui.DeleteContactTitle"] = "Delete contact",
        ["ui.DeleteContactConfirm"] = "Delete contact “{0}”?",
        ["ui.SaveContact"] = "Save contact",
        ["ui.ImportContacts"] = "Import vCard…",
        ["ui.ExportContacts"] = "Export vCard…",
        ["ui.ContactNameRequired"] = "Contact name is required.",
        ["ui.ContactNameDuplicate"] = "Another contact already uses this name.",
        ["ui.ContactInUse"] = "This contact has history and cannot be deleted.",
        ["ui.ContactSaved"] = "Contact saved.",
        ["ui.ContactDeleted"] = "Contact deleted.",
        ["ui.ContactsImported"] = "Imported {0} contacts ({1} updated).",
        ["ui.ContactsImportEmpty"] = "The selected vCard file did not contain any contacts.",
        ["ui.ContactsImportFailed"] = "Could not read the vCard file: {0}",
        ["ui.ContactsExported"] = "Exported {0} contacts.",
        ["ui.ContactsExportFailed"] = "Could not write the vCard file: {0}",
        ["ui.VCardFiles"] = "vCard files"
    };

    private static readonly Dictionary<string, string> Lithuanian = new()
    {
        ["ui.Lending"] = "Skolinimas",
        ["ui.ToolbarLend"] = "Paskolinti",
        ["ui.ToolbarReturn"] = "Grąžinti",
        ["ui.ToolbarEdit"] = "Redaguoti paskolą",
        ["ui.EditLending"] = "Redaguoti skolinimo informaciją",
        ["ui.ConfirmReturn"] = "Pažymėti pasirinktas paskolas kaip grąžintas?",
        ["ui.NoActiveLoansToReturn"] = "Pasirinkti elementai neturi aktyvių paskolų, kurias būtų galima grąžinti.",
        ["ui.Loans"] = "Paskolos",
        ["ui.Borrower"] = "Skolininkas",
        ["ui.ManageBorrowers"] = "Tvarkyti skolininkus…",
        ["ui.ContactsRequireCatalog"] = "Atidarykite katalogą, kad galėtumėte tvarkyti jo kontaktus.",
        ["ui.LoanDateLabel"] = "Paskolinimo data",
        ["ui.LoanDueLabel"] = "Grąžinimo data (neprivaloma)",
        ["ui.LoanNote"] = "Paskolos pastaba (neprivaloma)",
        ["ui.DateFormatHint"] = "Datos formatas: YYYY-MM-DD",
        ["ui.MarkLent"] = "Pažymėti kaip paskolintą",
        ["ui.MarkReturned"] = "Pažymėti kaip grąžintą",
        ["ui.LoanHistory"] = "Paskolų istorija",
        ["ui.NoLoanHistory"] = "Šis elementas dar neturi paskolų istorijos.",
        ["ui.LoanChangesSave"] = "Paskolų ir skolininkų veiksmai išsaugomi iš karto.",
        ["ui.LoanInvalidEdit"] = "Prieš išsaugant patikrinkite skolininką, paskolos būseną ir datas.",
        ["ui.ActiveLoans"] = "Aktyvios paskolos",
        ["ui.OverdueLoans"] = "Vėluojančios paskolos",
        ["ui.LentTo"] = "Paskolinta",
        ["ui.LoanReturnedOn"] = "Grąžinta {0}",
        ["ui.LoanDateValue"] = "Paskolinta {0}",
        ["ui.LoanDueValue"] = "Grąžinti iki {0}",
        ["ui.LoanBadge"] = "Paskolinta",
        ["ui.LoanOverdueBadge"] = "Vėluoja",
        ["ui.ContactLentItems"] = "Paskolinti elementai",
        ["ui.NoLentItems"] = "Šiam kontaktui šiuo metu nieko nėra paskolinta.",
        ["ui.ManageContacts"] = "Tvarkyti kontaktus",
        ["ui.Contacts"] = "Kontaktai",
        ["ui.ContactDetails"] = "Informacija",
        ["ui.ChooseContactHint"] = "Pridėkite ar importuokite kontaktą arba pasirinkite jį iš sąrašo.",
        ["ui.ContactIdentity"] = "Vardas",
        ["ui.ContactChannels"] = "Kontaktinė informacija",
        ["ui.ContactWork"] = "Darbovietė",
        ["ui.ContactMethodType"] = "Susisiekimo būdas",
        ["ui.ContactMethodValue"] = "Kontaktinė reikšmė",
        ["ui.AddContactMethod"] = "Pridėti susisiekimo būdą",
        ["ui.RemoveContactMethod"] = "Pašalinti susisiekimo būdą",
        ["ui.ContactDisplayName"] = "Rodomas vardas",
        ["ui.ContactPhone"] = "Telefonas",
        ["ui.ContactFax"] = "Faksas",
        ["ui.ContactEmail"] = "El. paštas",
        ["ui.ContactWebPage"] = "Tinklalapis",
        ["ui.ContactMessenger"] = "Pranešimų programa",
        ["ui.ContactAddress"] = "Adresas",
        ["ui.ContactCompany"] = "Įmonė",
        ["ui.ContactPosition"] = "Pareigos",
        ["ui.NewContact"] = "Naujas kontaktas",
        ["ui.DeleteContact"] = "Ištrinti kontaktą",
        ["ui.DeleteContactTitle"] = "Ištrinti kontaktą",
        ["ui.DeleteContactConfirm"] = "Ištrinti kontaktą „{0}“?",
        ["ui.SaveContact"] = "Išsaugoti kontaktą",
        ["ui.ImportContacts"] = "Importuoti vCard…",
        ["ui.ExportContacts"] = "Eksportuoti vCard…",
        ["ui.ContactNameRequired"] = "Būtinas kontakto vardas.",
        ["ui.ContactNameDuplicate"] = "Kitas kontaktas jau naudoja šį vardą.",
        ["ui.ContactInUse"] = "Šis kontaktas turi istoriją, todėl jo ištrinti negalima.",
        ["ui.ContactSaved"] = "Kontaktas išsaugotas.",
        ["ui.ContactDeleted"] = "Kontaktas ištrintas.",
        ["ui.ContactsImported"] = "Importuota kontaktų: {0} (atnaujinta: {1}).",
        ["ui.ContactsImportEmpty"] = "Pasirinktame vCard faile nebuvo kontaktų.",
        ["ui.ContactsImportFailed"] = "Nepavyko perskaityti vCard failo: {0}",
        ["ui.ContactsExported"] = "Eksportuota kontaktų: {0}.",
        ["ui.ContactsExportFailed"] = "Nepavyko įrašyti vCard failo: {0}",
        ["ui.VCardFiles"] = "vCard failai"
    };

    private static readonly IReadOnlyDictionary<string, string> Translations = new Dictionary<string, string>
    {
        ["en"] = Serialize(English),
        ["lt"] = Serialize(Lithuanian)
    };

    private static string Serialize(Dictionary<string, string> values) =>
        new SerializerBuilder().Build().Serialize(values);

    private void OnCatalogChanged(object? sender, CatalogLifecycle lifecycle) =>
        OnCatalogLifecycle(lifecycle, provider?.CatalogPath);

    private void Invalidate()
    {
        cachedRepository = null;
        cachedService = null;
        activeLoans.Clear();
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private CatalogLoanService? Service()
    {
        if (provider?.Repository is not { } repository)
        {
            return null;
        }

        if (!ReferenceEquals(repository, cachedRepository) || cachedService is null)
        {
            cachedRepository = repository;
            cachedService = CatalogLoanService.Open(repository);
        }

        cachedService.CatalogPath = provider.CatalogPath ?? string.Empty;
        return cachedService;
    }

    private void RefreshActiveLoans()
    {
        activeLoans.Clear();
        if (Service() is not { } service)
        {
            return;
        }

        foreach (var (entryId, state) in service.GetActiveLoans(DateOnly.FromDateTime(DateTime.Today)))
        {
            activeLoans[entryId] = state;
        }
    }

    private void SeedStatusVariant()
    {
        if (provider?.Repository?.Collection?.Database is not { } database ||
            Attribute.GetCustomAttribute(typeof(StatusVariantDocument), typeof(CouchbaseDocument))
                is not CouchbaseDocument mapping)
        {
            return;
        }

        var collection = database.GetCollection(mapping.CollectionName, Collection.DefaultScopeName)
            ?? database.CreateCollection(mapping.CollectionName, Collection.DefaultScopeName);
        var repository = new StatusVariantDocumentRepository();
        repository.Initialize(typeof(StatusVariantDocument), mapping.CollectionName, collection);
        repository.EnsureOptionalStatus(new StatusVariantDocument
        {
            Id = "status-loaned-out",
            Name = "Loaned Out",
            IconGlyph = "Lucide:Handshake",
            IconColor = "#F97316",
            ItemTypes = [CatalogDocumentType.Media, CatalogDocumentType.File]
        });
    }
}
