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

    public const string Loans = "ui.Loans";
    public const string Borrower = "ui.Borrower";
    public const string ManageBorrowers = "ui.ManageBorrowers";
    public const string ContactsRequireCatalog = "ui.ContactsRequireCatalog";
    public const string LoanDateLabel = "ui.LoanDateLabel";
    public const string LoanDueLabel = "ui.LoanDueLabel";
    public const string DateFormatHint = "ui.DateFormatHint";
    public const string LoanNote = "ui.LoanNote";
    public const string ToolbarLend = "ui.ToolbarLend";
    public const string ToolbarReturn = "ui.ToolbarReturn";
    public const string ToolbarEdit = "ui.ToolbarEdit";
    public const string Lending = "ui.Lending";
    public const string EditLending = "ui.EditLending";
    public const string ConfirmReturn = "ui.ConfirmReturn";
    public const string NoActiveLoansToReturn = "ui.NoActiveLoansToReturn";
    public const string MarkLent = "ui.MarkLent";
    public const string MarkReturned = "ui.MarkReturned";
    public const string LoanHistory = "ui.LoanHistory";
    public const string NoLoanHistory = "ui.NoLoanHistory";
    public const string LoanChangesSave = "ui.LoanChangesSave";
    public const string LoanInvalidEdit = "ui.LoanInvalidEdit";
    public const string ActiveLoans = "ui.ActiveLoans";
    public const string OverdueLoans = "ui.OverdueLoans";
    public const string LentTo = "ui.LentTo";
    public const string LoanReturnedOn = "ui.LoanReturnedOn";
    public const string LoanDateValue = "ui.LoanDateValue";
    public const string LoanDueValue = "ui.LoanDueValue";
    public const string LoanBadge = "ui.LoanBadge";
    public const string LoanOverdueBadge = "ui.LoanOverdueBadge";
    public const string ContactLentItems = "ui.ContactLentItems";
    public const string NoLentItems = "ui.NoLentItems";
    public const string ManageContacts = "ui.ManageContacts";
    public const string Contacts = "ui.Contacts";
    public const string ContactDetails = "ui.ContactDetails";
    public const string ContactDisplayName = "ui.ContactDisplayName";
    public const string ContactPhone = "ui.ContactPhone";
    public const string ContactFax = "ui.ContactFax";
    public const string ContactEmail = "ui.ContactEmail";
    public const string ContactWebPage = "ui.ContactWebPage";
    public const string ContactMessenger = "ui.ContactMessenger";
    public const string ContactAddress = "ui.ContactAddress";
    public const string ContactCompany = "ui.ContactCompany";
    public const string ContactPosition = "ui.ContactPosition";
    public const string NewContact = "ui.NewContact";
    public const string DeleteContact = "ui.DeleteContact";
    public const string DeleteContactTitle = "ui.DeleteContactTitle";
    public const string DeleteContactConfirm = "ui.DeleteContactConfirm";
    public const string SaveContact = "ui.SaveContact";
    public const string ImportContacts = "ui.ImportContacts";
    public const string ExportContacts = "ui.ExportContacts";
    public const string ContactNameRequired = "ui.ContactNameRequired";
    public const string ContactNameDuplicate = "ui.ContactNameDuplicate";
    public const string ContactInUse = "ui.ContactInUse";
    public const string ContactSaved = "ui.ContactSaved";
    public const string ContactDeleted = "ui.ContactDeleted";
    public const string ContactsImported = "ui.ContactsImported";
    public const string ContactsImportEmpty = "ui.ContactsImportEmpty";
    public const string ContactsImportFailed = "ui.ContactsImportFailed";
    public const string ContactsExported = "ui.ContactsExported";
    public const string ContactsExportFailed = "ui.ContactsExportFailed";
    public const string VCardFiles = "ui.VCardFiles";
}
