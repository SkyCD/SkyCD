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
    public class MergeTagsAction : UndoableActionBase
    {
        private readonly CatalogDocumentRepository _catalogRepository;
        private readonly TagDocumentRepository _tagRepository;
        private readonly string _sourceTagId;
        private readonly string _sourceTagName;
        private readonly string _targetTagId;
        private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _affectedOldTagIds;

        public MergeTagsAction(
            CatalogDocumentRepository catalogRepository,
            TagDocumentRepository tagRepository,
            string sourceTagId,
            string sourceTagName,
            string targetTagId,
            IReadOnlyDictionary<string, IReadOnlyList<string>> affectedOldTagIds)
            : base("Merge Tags")
        {
            _catalogRepository = catalogRepository ?? throw new ArgumentNullException(nameof(catalogRepository));
            _tagRepository = tagRepository ?? throw new ArgumentNullException(nameof(tagRepository));
            _sourceTagId = sourceTagId ?? throw new ArgumentNullException(nameof(sourceTagId));
            _sourceTagName = sourceTagName ?? throw new ArgumentNullException(nameof(sourceTagName));
            _targetTagId = targetTagId ?? throw new ArgumentNullException(nameof(targetTagId));
            _affectedOldTagIds = affectedOldTagIds ?? throw new ArgumentNullException(nameof(affectedOldTagIds));
        }

        public override bool CanUndo => true;
        public override bool CanRedo => true;

        public override IReadOnlyList<string> AffectedEntryIds => _affectedOldTagIds.Keys.ToArray();

        public override Task UndoAsync()
        {
            if (_tagRepository.Get(_sourceTagId) is null)
            {
                _tagRepository.Save(_sourceTagId, new TagDocument { Id = _sourceTagId, Name = _sourceTagName });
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
                    .Where(id => !string.Equals(id, _sourceTagId, StringComparison.Ordinal))
                    .Append(_targetTagId)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray());
            }

            using var stored = _tagRepository.Collection.GetDocument(_sourceTagId);
            if (stored is not null)
            {
                _tagRepository.Collection.Delete(stored);
            }

            return Task.CompletedTask;
        }
    }
}
