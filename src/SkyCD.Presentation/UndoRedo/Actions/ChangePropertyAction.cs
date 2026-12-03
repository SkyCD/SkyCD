using System.Threading.Tasks;
using System;
using System.Linq;
using SkyCD.Core.UndoRedo;
using SkyCD.Documents.Repository;
using SkyCD.Documents;
using SkyCD.Documents.Collections;

namespace SkyCD.Presentation.UndoRedo.Actions
{
    public class ChangePropertyAction : UndoableActionBase
    {
        private readonly CatalogDocumentRepository _repository;
        private readonly string _documentId;
        private readonly string _propertyName;
        private readonly object? _oldValue;
        private readonly object? _newValue;
        private readonly bool _useExactName;
        private readonly bool _oldKeyExists;
        private readonly bool _newKeyExists;

        public ChangePropertyAction(
            CatalogDocumentRepository repository,
            string documentId,
            string propertyName,
            object? oldValue,
            object? newValue)
            : base("Change Property")
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _documentId = documentId ?? throw new ArgumentNullException(nameof(documentId));
            _propertyName = propertyName ?? throw new ArgumentNullException(nameof(propertyName));
            _oldValue = oldValue;
            _newValue = newValue;
        }

        internal ChangePropertyAction(CatalogDocumentRepository repository, string documentId, string propertyName,
            bool oldKeyExists, object? oldValue, bool newKeyExists, object? newValue)
            : this(repository, documentId, propertyName, oldValue, newValue)
        {
            _useExactName = true;
            _oldKeyExists = oldKeyExists;
            _newKeyExists = newKeyExists;
        }

        public override bool CanUndo => true;
        public override bool CanRedo => true;

        public override Task UndoAsync() => ChangePropertyAsync(_oldKeyExists, _oldValue);
        public override Task RedoAsync() => ChangePropertyAsync(_newKeyExists, _newValue);

        private Task ChangePropertyAsync(bool keyExists, object? toValue)
        {
            var doc = _repository.Get(_documentId);
            if (doc is null)
                return Task.CompletedTask;

            var updatedProperties = _useExactName
                ? RestoreExactProperty(doc.Properties, keyExists, toValue)
                : RestoreProperty(doc.Properties, toValue);

            var updatedDoc = new CatalogDocument
            {
                Id = doc.Id,
                Name = doc.Name,
                ParentId = doc.ParentId,
                Type = doc.Type,
                Size = doc.Size,
                ChildrenCount = doc.ChildrenCount,
                ContentsState = doc.ContentsState,
                Status = doc.Status,
                UnresolvedAscdStatus = doc.UnresolvedAscdStatus,
                Properties = updatedProperties
            };
            _repository.Save(_documentId, updatedDoc);
            return Task.CompletedTask;
        }

        private PropertiesCollection RestoreExactProperty(PropertiesCollection properties, bool keyExists, object? value)
        {
            var exact = properties.ToDictionary(property => property.Key, property => property.Value, StringComparer.Ordinal);
            if (keyExists)
                exact[_propertyName] = value;
            else
                exact.Remove(_propertyName);
            return new PropertiesCollection(exact);
        }

        private PropertiesCollection RestoreProperty(PropertiesCollection properties, object? value)
        {
            var copy = new PropertiesCollection(properties);
            if (value is not null)
                copy[_propertyName] = value;
            else
                copy.Remove(_propertyName);
            return copy;
        }
    }
}
