using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.UndoRedo;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;

namespace SkyCD.Presentation.UndoRedo.Actions
{
    public class DeleteTagAction : UndoableActionBase
    {
        private readonly CatalogDocumentRepository _catalogRepository;
        private readonly TagDocumentRepository _tagRepository;
        private readonly string _tagId;
        private readonly string _tagName;
        private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _affectedOldTagIds;

        public DeleteTagAction(
            CatalogDocumentRepository catalogRepository,
            TagDocumentRepository tagRepository,
            string tagId,
            string tagName,
            IReadOnlyDictionary<string, IReadOnlyList<string>> affectedOldTagIds)
            : base("Delete Tag")
        {
            _catalogRepository = catalogRepository ?? throw new ArgumentNullException(nameof(catalogRepository));
            _tagRepository = tagRepository ?? throw new ArgumentNullException(nameof(tagRepository));
            _tagId = tagId ?? throw new ArgumentNullException(nameof(tagId));
            _tagName = tagName ?? throw new ArgumentNullException(nameof(tagName));
            _affectedOldTagIds = affectedOldTagIds ?? throw new ArgumentNullException(nameof(affectedOldTagIds));
        }

        public override bool CanUndo => true;
        public override bool CanRedo => true;

        public override IReadOnlyList<string> AffectedEntryIds => _affectedOldTagIds.Keys.ToArray();

        public override Task UndoAsync()
        {
            if (_tagRepository.Get(_tagId) is null)
            {
                _tagRepository.Save(_tagId, new TagDocument { Id = _tagId, Name = _tagName });
            }

            foreach (var (entryId, oldTagIds) in _affectedOldTagIds)
            {
                CatalogTagStorage.WriteTagIds(_catalogRepository, entryId, oldTagIds);
            }

            return Task.CompletedTask;
        }

        public override Task RedoAsync()
        {
            foreach (var (entryId, oldTagIds) in _affectedOldTagIds)
            {
                CatalogTagStorage.WriteTagIds(_catalogRepository, entryId, oldTagIds
                    .Where(id => !string.Equals(id, _tagId, StringComparison.Ordinal))
                    .ToArray());
            }

            using var stored = _tagRepository.Collection.GetDocument(_tagId);
            if (stored is not null)
            {
                _tagRepository.Collection.Delete(stored);
            }

            return Task.CompletedTask;
        }
    }
}
