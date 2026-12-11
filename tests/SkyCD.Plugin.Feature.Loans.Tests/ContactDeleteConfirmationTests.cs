using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Feature.Loans.Views;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class ContactDeleteConfirmationTests
{
    [Fact]
    public async Task DeleteContactAsksForConfirmationAndDeletesOnYes()
    {
        TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        try
        {
            using var workspace = new TestWorkspace();
            using var database = OpenDatabase(workspace.Root);
            var service = CatalogLoanService.Open(OpenCatalog(database));
            service.CreateContact(new BorrowerDocument { Id = "alice", Name = "Alice" });
            var dialogs = new RecordingDialogApi(QuestionResult.Yes);
            var viewModel = new ContactsDialogViewModel(service, null, dialogs);
            viewModel.SelectedContact = viewModel.Contacts.Single(item => item.Id == "alice");

            await viewModel.DeleteContactCommand.ExecuteAsync(null);

            var question = Assert.Single(dialogs.Questions);
            Assert.Equal(
                LoansKeys.Text.Get(LoansKeys.DeleteContactTitle),
                question.Title);
            Assert.Equal(
                LoansKeys.Text.Format(LoansKeys.DeleteContactConfirm, "Alice"),
                question.Question);
            Assert.Empty(viewModel.Contacts);
            Assert.Empty(service.GetContacts());
            Assert.Equal(
                LoansKeys.Text.Get(LoansKeys.ContactDeleted),
                viewModel.StatusText);
        }
        finally
        {
            TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        }
    }

    [Theory]
    [InlineData(QuestionResult.No)]
    [InlineData(QuestionResult.Cancel)]
    public async Task DeleteContactKeepsDataWhenConfirmationDeclines(QuestionResult answer)
    {
        TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        try
        {
            using var workspace = new TestWorkspace();
            using var database = OpenDatabase(workspace.Root);
            var service = CatalogLoanService.Open(OpenCatalog(database));
            service.CreateContact(new BorrowerDocument { Id = "alice", Name = "Alice" });
            service.CreateContact(new BorrowerDocument { Id = "bob", Name = "Bob" });
            var dialogs = new RecordingDialogApi(answer);
            var viewModel = new ContactsDialogViewModel(service, null, dialogs);
            viewModel.SelectedContact = viewModel.Contacts.Single(item => item.Id == "alice");

            await viewModel.DeleteContactCommand.ExecuteAsync(null);

            var question = Assert.Single(dialogs.Questions);
            Assert.Contains("Alice", question.Question, StringComparison.Ordinal);
            Assert.Equal(["alice", "bob"], viewModel.Contacts.Select(item => item.Id));
            Assert.Equal(2, service.GetContacts().Count);
            Assert.Equal(string.Empty, viewModel.StatusText);
            Assert.Equal(string.Empty, viewModel.Error);
        }
        finally
        {
            TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        }
    }

    [Fact]
    public async Task DeleteContactProceedsWithoutPromptWhenNoDialogApiIsProvided()
    {
        TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        try
        {
            using var workspace = new TestWorkspace();
            using var database = OpenDatabase(workspace.Root);
            var service = CatalogLoanService.Open(OpenCatalog(database));
            service.CreateContact(new BorrowerDocument { Id = "alice", Name = "Alice" });
            var viewModel = new ContactsDialogViewModel(service);
            viewModel.SelectedContact = viewModel.Contacts.Single(item => item.Id == "alice");

            await viewModel.DeleteContactCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.Contacts);
            Assert.Empty(service.GetContacts());
        }
        finally
        {
            TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        }
    }

    [Fact]
    public async Task DeleteContactDiscardsUnsavedDraftWithoutPrompting()
    {
        TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        try
        {
            using var workspace = new TestWorkspace();
            using var database = OpenDatabase(workspace.Root);
            var service = CatalogLoanService.Open(OpenCatalog(database));
            var dialogs = new RecordingDialogApi(QuestionResult.Yes);
            var viewModel = new ContactsDialogViewModel(service, null, dialogs);
            viewModel.AddContactCommand.Execute(null);
            Assert.Single(viewModel.Contacts);

            await viewModel.DeleteContactCommand.ExecuteAsync(null);

            Assert.Empty(dialogs.Questions);
            Assert.Empty(viewModel.Contacts);
            Assert.Empty(service.GetContacts());
        }
        finally
        {
            TranslationCatalogRegistration.Register(LocalizationService.Current, LoansKeys.Namespace,
                TestTranslationRegistry.Collect(registry => new LoansPlugin(TestHostDialogService.Instance, TestUserConfigurationService.Instance, registry: registry)));
        }
    }

    private static Database OpenDatabase(string directory) =>
        new("loans-contacts-delete", new DatabaseConfiguration { Directory = directory });

    private static CatalogDocumentRepository OpenCatalog(Database database)
    {
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        return repository;
    }

    private sealed class RecordingDialogApi(QuestionResult answer) : IHostDialogService
    {
        public List<QuestionRequest> Questions { get; } = new();

        public Task<QuestionResult> AskAsync(QuestionRequest request)
        {
            Questions.Add(request);
            return Task.FromResult(answer);
        }

        public Task<QuestionResult> ShowAsync(string title, int width, int height,
            Func<Action<QuestionResult>, object> createContent) =>
            Task.FromResult(QuestionResult.Cancel);
    }
}
