using Couchbase.Lite;
using Couchbase.Lite.Query;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.Database.CouchbaseLite;

namespace SkyCD.Core.Storage;

internal static class LegacyLoansStorageMigration
{
    internal const string PluginId = "skycd.loans";
    private const string Marker = "legacy-loans-v1";

    internal static void CopyToPluginStorage(CblDatabase database, AppPluginStorageApi storage)
    {
        DatabaseGate.Run(database, () =>
        {
            var migrations = storage.OpenCollection("migrations");
            if (migrations.Get(Marker) is not null)
            {
                return;
            }

            var borrowers = storage.OpenCollection("borrowers");
            var loans = storage.OpenCollection("loans");
            DatabaseGate.InBatch(database, () =>
            {
                Copy("borrowers", borrowers);
                Copy("loans", loans);
                migrations.Upsert(Marker, new System.Collections.Generic.Dictionary<string, object?>());
            });
        });

        void Copy(string name, SkyCD.SDK.Capabilities.Storage.IPluginCollection target)
        {
            if (database.GetCollection(name, Collection.DefaultScopeName) is not { } source)
            {
                return;
            }

            using var query = QueryBuilder
                .Select(SelectResult.Expression(Meta.ID).As("documentId"), SelectResult.All().From("legacy"))
                .From(DataSource.Collection(source).As("legacy"));
            using var rows = query.Execute();
            foreach (var row in rows)
            {
                if (row.GetString("documentId") is { } id && target.Get(id) is null &&
                    row.GetDictionary("legacy") is { } fields)
                {
                    target.Upsert(id, fields.ToDictionary());
                }
            }
        }
    }
}
