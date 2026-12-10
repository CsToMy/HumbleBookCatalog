using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HumbleBookCatalog.Models;

internal sealed record class BookMetadata
{
    [JsonPropertyName("authors")]
    public required IReadOnlyList<string> Authors { get; init; }

    [JsonPropertyName("isbn10")]
    public string? ISBN10 { get; init; }

    [JsonPropertyName("isbn13")]
    public string? ISBN13 { get; init; }

    [JsonPropertyName("publishedDate")]
    public string? PublishedDate { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("pageCount")]
    public required int PageCount { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("language")]
    public required string Language { get; init; }

    [JsonPropertyName("bookId")]
    public required Guid BookId { get; init; }
}
