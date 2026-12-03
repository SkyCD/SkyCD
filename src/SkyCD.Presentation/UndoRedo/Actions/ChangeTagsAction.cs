using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.UndoRedo;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;

namespace SkyCD.Presentation.UndoRedo.Actions
{
    public class ChangeTagsAction : UndoableActionBase
    {
        private readonly CatalogDocumentRepository _repository;
        private readonly string _documentId;
        private readonly IReadOnlyList<string> _oldTagIds;
        private readonly IReadOnlyList<string> _newTagIds;

        public ChangeTagsAction(
            CatalogDocumentRepository repository,
            string documentId,
            IEnumerable<string> oldTagIds,
            IEnumerable<string> newTagIds)
            : base("Change Tags")
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _documentId = documentId ?? throw new ArgumentNullException(nameof(documentId));
            _oldTagIds = oldTagIds?.ToArray() ?? [];
            _newTagIds = newTagIds?.ToArray() ?? [];
        }

        public override bool CanUndo => true;
        public override bool CanRedo => true;

        public override IReadOnlyList<string> AffectedEntryIds => [_documentId];

        public override Task UndoAsync()
        {
            return ChangeTagsAsync(_oldTagIds);
        }

        public override Task RedoAsync()
        {
            return ChangeTagsAsync(_newTagIds);
        }

        private Task ChangeTagsAsync(IReadOnlyList<string> toTagIds)
        {
            if (_repository.Get(_documentId) is null)
                return Task.CompletedTask;

            CatalogTagStorage.WriteTagIds(_repository, _documentId, toTagIds);
            return Task.CompletedTask;
        }
    }
}
