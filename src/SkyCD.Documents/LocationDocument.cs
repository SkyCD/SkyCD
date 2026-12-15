using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents.Repository;

namespace SkyCD.Documents;

[CouchbaseDocument("locations", repositoryType: typeof(LocationDocumentRepository))]
public sealed class LocationDocument
{
    [Id] public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsGeographic { get; set; }
    public string? Address { get; set; }
    public string? CountryCode { get; set; }
    public string? City { get; set; }
    public string? Floor { get; set; }
    public string? Unit { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}
