using System.Text.Json.Serialization;

namespace HumbleBookCatalog.Models;

internal sealed record class CatalogEntry
{
    [JsonPropertyName("book")]
    public required Book Book { get; init; }

    [JsonPropertyName("metadata")]
    public BookMetadata? Metadata { get; init; }
}
