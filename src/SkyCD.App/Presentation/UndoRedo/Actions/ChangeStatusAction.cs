using System.Threading.Tasks;
using System;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.UndoRedo;
using SkyCD.Documents.Repository;
using SkyCD.Documents;

namespace SkyCD.Presentation.UndoRedo.Actions
{
    public class ChangeStatusAction : UndoableActionBase
    {
        private readonly CatalogDocumentRepository _repository;
        private readonly string _documentId;
        private readonly string? _oldStatus;
        private readonly string? _newStatus;
        private readonly string? _oldUnresolvedAscdStatus;

        public ChangeStatusAction(
            CatalogDocumentRepository repository,
            string documentId,
            string? oldStatus,
            string? newStatus,
            string? oldUnresolvedAscdStatus = null)
            : base("Change Status")
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _documentId = documentId ?? throw new ArgumentNullException(nameof(documentId));
            _oldStatus = oldStatus;
            _newStatus = newStatus;
            _oldUnresolvedAscdStatus = oldUnresolvedAscdStatus;
        }

        public override bool CanUndo => true;
        public override bool CanRedo => true;

        public override Task UndoAsync()
        {
            return ChangeStatusAsync(_oldStatus, _oldUnresolvedAscdStatus);
        }

        public override Task RedoAsync()
        {
            return ChangeStatusAsync(_newStatus, null);
        }

        private Task ChangeStatusAsync(string? toStatus, string? unresolvedAscdStatus)
        {
            var doc = _repository.Get(_documentId);
            if (doc is null)
                return Task.CompletedTask;

            var updatedDoc = doc.WithStatus(toStatus, unresolvedAscdStatus);
            _repository.Save(_documentId, updatedDoc);
            return Task.CompletedTask;
        }
    }
}
