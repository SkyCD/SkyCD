using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Models;

/// <summary>Short localization keys owned by the loans plugin, resolved in <see cref="Namespace"/>.</summary>
public static class LoansKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(LoansKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.loans";

    public const string Loans = "dialog.loan.s";
    public const string Borrower = "dialog.loan.label";
    public const string ManageBorrowers = "window.general.manageBorrowers";
    public const string ContactsRequireCatalog = "window.contacts.requireCatalog";
    public const string LoanDateLabel = "dialog.loan.dateLabel";
    public const string LoanDueLabel = "dialog.loan.dueLabel";
    public const string DateFormatHint = "window.general.dateFormatHint";
    public const string LoanNote = "dialog.loan.note";
    public const string ToolbarLend = "toolbar.main.lend";
    public const string ToolbarReturn = "toolbar.main.return";
    public const string ToolbarEdit = "toolbar.main.edit";
    public const string Lending = "window.loans.label";
    public const string EditLending = "window.general.editLending";
    public const string ConfirmReturn = "window.general.confirmReturn";
    public const string NoActiveLoansToReturn = "window.general.noActiveLoansToReturn";
    public const string MarkLent = "window.general.markLent";
    public const string MarkReturned = "window.general.markReturned";
    public const string LoanHistory = "dialog.loan.history";
    public const string NoLoanHistory = "window.general.noLoanHistory";
    public const string LoanChangesSave = "dialog.loan.changesSave";
    public const string LoanInvalidEdit = "dialog.loan.invalidEdit";
    public const string ActiveLoans = "window.general.activeLoans";
    public const string OverdueLoans = "window.general.overdueLoans";
    public const string LentTo = "window.general.lentTo";
    public const string LoanReturnedOn = "dialog.loan.returnedOn";
    public const string LoanDateValue = "dialog.loan.dateValue";
    public const string LoanDueValue = "dialog.loan.dueValue";
    public const string LoanBadge = "dialog.loan.badge";
    public const string LoanOverdueBadge = "dialog.loan.overdueBadge";
    public const string ContactLentItems = "dialog.contact.lentItems";
    public const string NoLentItems = "window.general.noLentItems";
    public const string ManageContacts = "window.general.manageContacts";
    public const string Contacts = "window.contacts.label";
    public const string ContactDetails = "dialog.contact.details";
    public const string ContactDisplayName = "dialog.contact.displayName";
    public const string ContactPhone = "dialog.contact.phone";
    public const string ContactFax = "dialog.contact.fax";
    public const string ContactEmail = "dialog.contact.email";
    public const string ContactWebPage = "dialog.contact.webPage";
    public const string ContactMessenger = "dialog.contact.messenger";
    public const string ContactAddress = "dialog.contact.address";
    public const string ContactCompany = "dialog.contact.company";
    public const string ContactPosition = "dialog.contact.position";
    public const string NewContact = "window.general.newContact";
    public const string DeleteContact = "window.general.deleteContact";
    public const string DeleteContactTitle = "window.general.deleteContactTitle";
    public const string DeleteContactConfirm = "window.general.deleteContactConfirm";
    public const string SaveContact = "window.general.saveContact";
    public const string ImportContacts = "window.general.importContacts";
    public const string ExportContacts = "window.general.exportContacts";
    public const string ContactNameRequired = "message.general.contactNameRequired";
    public const string ContactNameDuplicate = "message.general.contactNameDuplicate";
    public const string ContactInUse = "dialog.contact.inUse";
    public const string ContactSaved = "dialog.contact.saved";
    public const string ContactDeleted = "dialog.contact.deleted";
    public const string ContactsImported = "window.contacts.imported";
    public const string ContactsImportEmpty = "window.contacts.importEmpty";
    public const string ContactsImportFailed = "message.general.contactsImportFailed";
    public const string ContactsExported = "window.contacts.exported";
    public const string ContactsExportFailed = "message.general.contactsExportFailed";
    public const string VCardFiles = "window.general.vCardFiles";
}
