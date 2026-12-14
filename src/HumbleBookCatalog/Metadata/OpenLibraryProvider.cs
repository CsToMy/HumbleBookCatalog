using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Metadata;

internal sealed class OpenLibraryProvider(HttpClient client) : IBookMetaDataProvider
{
    private readonly HttpClient _client = client is not null
        ? client
        : throw new ArgumentNullException("Http Client cannot be null.");

    public async Task<BookMetadata?> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book, nameof(book));

        var searchUri = CreateSearchUri(book);
        using var searchResponse = await _client.GetAsync(searchUri, cancellationToken);
        
        // ToDo: apply retry logic here
        searchResponse.EnsureSuccessStatusCode();
        string searchContent = await searchResponse.Content.ReadAsStringAsync(cancellationToken);

        // if there is no edition match, then proper metadata cannot be created
        var editionUri = CreateEditionUri(searchContent);
        if (editionUri is null)
        {
            return null;
        }

        using var editionResponse = await _client.GetAsync(editionUri, cancellationToken);

        // ToDo: apply retry logic here
        editionResponse.EnsureSuccessStatusCode();
        
        string editionContent = await editionResponse.Content.ReadAsStringAsync(cancellationToken);
        
        var metaData = ExtractMetaData(editionContent, searchContent, book.BookId);
        return metaData;
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    private static Uri CreateSearchUri(Book book)
    {
        var query = string.Join("&",
            $"title={Uri.EscapeDataString(book.Title)}",
            "fields=key,title,author_name,first_publish_year,editions,editions.key,editions.title,editions.publisher,editions.isbn_10,editions.isbn_13,editions.publish_date,editions.number_of_pages,editions.language",
            "limit=5");

        var uriBuilder = new UriBuilder("https", "openlibrary.org")
        {
            Path="search.json",
            Query = query
        };

        return uriBuilder.Uri;
    }

    private static Uri? CreateEditionUri(string searchResponse)
    {
        using var document = JsonDocument.Parse(searchResponse);

        if (!document.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        if (docs.GetArrayLength() == 0 || !docs[0].TryGetProperty("editions", out var editionsElement))
        {
            return null;
        }

        if (!editionsElement.TryGetProperty("docs", out docs) || docs.GetArrayLength() == 0)
        {
            return null;
        }

        if (!docs[0].TryGetProperty("key", out var keyElement) || keyElement.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var key = keyElement.GetString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }
        
        return new Uri($"https://openlibrary.org{key}.json", UriKind.Absolute);
    }

    private static BookMetadata ExtractMetaData(string editionContent, string searchContent, Guid bookId)
    {
        using var editionJson = JsonDocument.Parse(editionContent);

        var title = editionJson.RootElement.GetProperty("title").GetString()!;
        var pageCount = editionJson.RootElement.GetProperty("number_of_pages").GetInt32();
        var publishedDate = editionJson.RootElement.GetProperty("publish_date").GetString() ?? string.Empty;
        var isbn10 = editionJson.RootElement.GetProperty("isbn_10")[0].GetString() ?? string.Empty;
        var isbn13 = editionJson.RootElement.GetProperty("isbn_13")[0].GetString() ?? string.Empty;

        using var searchJson = JsonDocument.Parse(searchContent);

        var docs = searchJson.RootElement.GetProperty("docs");

        List<string> authors = [];
        string language = string.Empty;

        foreach(var doc in docs.EnumerateArray())
        {
            if (doc.TryGetProperty("language", out var langElement) && langElement.ValueKind == JsonValueKind.Array)
            {
                language = langElement.EnumerateArray().FirstOrDefault(l => l.GetString() == "eng").GetString() ?? string.Empty;
                authors.AddRange(
                    doc.GetProperty("author_name")
                    .EnumerateArray()
                    .Select(x => x.GetString())
                    .Where(x => !string.IsNullOrWhiteSpace(x))!
                );
            }
        }

        return new BookMetadata
        {
            BookId = bookId,
            Authors = authors,
            ISBN10 = isbn10,
            ISBN13 = isbn13,
            PublishedDate = publishedDate,
            Language = language,
            PageCount = pageCount,
            Title = title,
            Description = string.Empty,
        };
    }
}
