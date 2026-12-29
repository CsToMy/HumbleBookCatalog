using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Metadata;

internal sealed partial class OpenLibraryProvider(HttpClient client,
    TimeProvider? timeProvider = null) : IBookMetaDataProvider
{
    public const int MAX_RETRIES = 2;
    
    private readonly HttpClient _client = client is not null
        ? client
        : throw new ArgumentNullException("Http Client cannot be null.");

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private static readonly TimeSpan _initialRetryDelay = TimeSpan.FromSeconds(5);

    [GeneratedRegex(@"^/books/OL[0-9]+M\z")]
    private static partial Regex EditionKeyRegex();

    public async Task<BookMetadata?> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book, nameof(book));

        var searchUri = CreateSearchUri(book);
        using var searchResponse = await SendWithRetryAsync(searchUri, cancellationToken);
        if (searchResponse.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        searchResponse.EnsureSuccessStatusCode();
        
        string searchContent = await searchResponse.Content.ReadAsStringAsync(cancellationToken);

        // if there is no edition match, then proper metadata cannot be created
        var editionUri = CreateEditionUri(searchContent);
        if (editionUri is null)
        {
            return null;
        }

        using var editionResponse = await SendWithRetryAsync(editionUri, cancellationToken);
        if (editionResponse.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        editionResponse.EnsureSuccessStatusCode();        
        string editionContent = await editionResponse.Content.ReadAsStringAsync(cancellationToken);
        
        var metaData = ExtractMetaData(editionContent, searchContent, book.BookId);
        
        return metaData;
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);

        if (books.Count == 0)
        {
            return Array.Empty<BookMetadata>();
        }

        var metadataByBookId = new Dictionary<Guid, BookMetadata>();

        for (int i = 0; i < books.Count; i += 50)
        {
            var batch = books.Skip(i).Take(50).ToList();
            var searchUri = CreateBatchSearchUri(batch);

            using var searchResponse = await _client.GetAsync(searchUri, cancellationToken);
            var searchContent = await searchResponse.Content.ReadAsStringAsync(cancellationToken);
            using var searchDocument = JsonDocument.Parse(searchContent);

            if (!searchDocument.RootElement.TryGetProperty("docs", out var docs)
                || docs.ValueKind != JsonValueKind.Array
                || docs.GetArrayLength() == 0)
            {
                continue;
            }

            var matches = FindEditionMatches(batch, docs);
            if (matches.Count == 0)
            {
                continue;
            }

            var editionKeys = matches.Values
                .Select(match => $"OLID:{match.EditionKey[(match.EditionKey.LastIndexOf('/') + 1)..]}")
                .ToList();

            var editionsUri = CreateBooksApiUri(editionKeys);
            using var editionsResponse = await _client.GetAsync(editionsUri, cancellationToken);
            var editionsContent = await editionsResponse.Content.ReadAsStringAsync(cancellationToken);
            using var editionsDocument = JsonDocument.Parse(editionsContent);

            foreach (var match in matches.Values)
            {
                var bibKey = $"OLID:{match.EditionKey[(match.EditionKey.LastIndexOf('/') + 1)..]}";
                if (!editionsDocument.RootElement.TryGetProperty(bibKey, out var editionData)
                    || editionData.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                metadataByBookId[match.Book.BookId] = ExtractBatchMetadata(
                    editionData,
                    match.SearchDocument,
                    match.Book.BookId);
            }
        }

        return books
            .Where(book => metadataByBookId.ContainsKey(book.BookId))
            .Select(book => metadataByBookId[book.BookId])
            .ToList()
            .AsReadOnly();
    }

    private sealed record EditionMatch(Book Book, string EditionKey, JsonElement SearchDocument);

    private static Uri CreateBatchSearchUri(IReadOnlyList<Book> books)
    {
        var clauses = books.Select(book =>
        {
            var title = $"title:\\"{EscapeSolrPhrase(book.Title)}\\"";
            return string.IsNullOrWhiteSpace(book.Publisher)
                ? title
                : $"({title} AND publisher:\\"{EscapeSolrPhrase(book.Publisher)}\\")";
        });

        var query = string.Join(" OR ", clauses);
        var fields = "key,title,author_name,language,editions,editions.key,editions.publisher";

        return new UriBuilder("https", "openlibrary.org")
        {
            Path = "search.json",
            Query = $"q={Uri.EscapeDataString(query)}&fields={fields}&limit=250"
        }.Uri;
    }

    private static string EscapeSolrPhrase(string value)
    {
        return value.Replace("\\\\", "\\\\\\\\").Replace("\\\"", "\\\\\"");
    }

    private static Uri CreateBooksApiUri(IReadOnlyList<string> bibKeys)
    {
        var query = $"bibkeys={Uri.EscapeDataString(string.Join(",", bibKeys))}&jscmd=data";

        return new UriBuilder("https", "openlibrary.org")
        {
            Path = "api/books.json",
            Query = query
        }.Uri;
    }

    private static Dictionary<Guid, EditionMatch> FindEditionMatches(
        IReadOnlyList<Book> books,
        JsonElement docs)
    {
        var matches = new Dictionary<Guid, EditionMatch>();

        foreach (var book in books)
        {
            foreach (var searchDocument in docs.EnumerateArray())
            {
                if (searchDocument.ValueKind != JsonValueKind.Object
                    || !searchDocument.TryGetProperty("title", out var titleElement)
                    || titleElement.ValueKind != JsonValueKind.String
                    || !string.Equals(titleElement.GetString(), book.Title, StringComparison.OrdinalIgnoreCase)
                    || !searchDocument.TryGetProperty("editions", out var editionsElement)
                    || editionsElement.ValueKind != JsonValueKind.Object
                    || !editionsElement.TryGetProperty("docs", out var editionDocs)
                    || editionDocs.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var edition in editionDocs.EnumerateArray())
                {
                    if (edition.ValueKind != JsonValueKind.Object
                        || !edition.TryGetProperty("key", out var keyElement)
                        || keyElement.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var key = keyElement.GetString();
                    if (string.IsNullOrWhiteSpace(key) || !EditionKeyRegex().IsMatch(key))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(book.Publisher))
                    {
                        if (!edition.TryGetProperty("publisher", out var publisherElement)
                            || publisherElement.ValueKind != JsonValueKind.Array
                            || !publisherElement.EnumerateArray().Any(publisher =>
                                publisher.ValueKind == JsonValueKind.String
                                && string.Equals(publisher.GetString(), book.Publisher, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                    }

                    matches[book.BookId] = new EditionMatch(book, key, searchDocument.Clone());
                    break;
                }

                if (matches.ContainsKey(book.BookId))
                {
                    break;
                }
            }
        }

        return matches;
    }

    private static BookMetadata ExtractBatchMetadata(JsonElement editionData, JsonElement searchDocument, Guid bookId)
    {
        var title = editionData.TryGetProperty("title", out var titleElement)
            && titleElement.ValueKind == JsonValueKind.String
                ? titleElement.GetString() ?? string.Empty
                : string.Empty;

        var pageCount = editionData.TryGetProperty("number_of_pages", out var pageCountElement)
            && pageCountElement.ValueKind == JsonValueKind.Number
                ? pageCountElement.GetInt32()
                : -1;

        var publishedDate = editionData.TryGetProperty("publish_date", out var dateElement)
            && dateElement.ValueKind == JsonValueKind.String
                ? dateElement.GetString()
                : null;

        string? isbn10 = GetFirstIdentifier(editionData, "isbn_10");
        string? isbn13 = GetFirstIdentifier(editionData, "isbn_13");

        var authors = new List<string>();
        if (editionData.TryGetProperty("authors", out var authorElements)
            && authorElements.ValueKind == JsonValueKind.Array)
        {
            authors = authorElements.EnumerateArray()
                .Where(author => author.ValueKind == JsonValueKind.Object
                    && author.TryGetProperty("name", out var name)
                    && name.ValueKind == JsonValueKind.String)
                .Select(author => author.GetProperty("name").GetString())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToList()!;
        }

        if (authors.Count == 0
            && searchDocument.TryGetProperty("author_name", out var searchAuthors)
            && searchAuthors.ValueKind == JsonValueKind.Array)
        {
            authors = searchAuthors.EnumerateArray()
                .Where(author => author.ValueKind == JsonValueKind.String)
                .Select(author => author.GetString())
                .Where(author => !string.IsNullOrWhiteSpace(author))
                .ToList()!;
        }

        var language = string.Empty;
        if (editionData.TryGetProperty("languages", out var languages)
            && languages.ValueKind == JsonValueKind.Array)
        {
            language = languages.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("key", out var key)
                    && key.ValueKind == JsonValueKind.String)
                .Select(item => item.GetProperty("key").GetString())
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .Select(key => key![(key!.LastIndexOf('/') + 1)..])
                .FirstOrDefault(key => key == "eng")
                ?? string.Empty;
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

    private static string? GetFirstIdentifier(JsonElement editionData, string identifierName)
    {
        if (!editionData.TryGetProperty("identifiers", out var identifiers)
            || identifiers.ValueKind != JsonValueKind.Object
            || !identifiers.TryGetProperty(identifierName, out var values)
            || values.ValueKind != JsonValueKind.Array
            || values.GetArrayLength() == 0
            || values[0].ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return values[0].GetString();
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

        if (!document.RootElement.TryGetProperty("docs", out var docs)
            || docs.ValueKind != JsonValueKind.Array
            || docs.GetArrayLength() == 0)
        {
            return null;
        }

        if (docs[0].ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!docs[0].TryGetProperty("editions", out var editionsElement) || editionsElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!editionsElement.TryGetProperty("docs", out docs)
            || docs.ValueKind != JsonValueKind.Array
            || docs.GetArrayLength() == 0)
        {
            return null;
        }

        if (!docs[0].TryGetProperty("key", out var keyElement) || keyElement.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("Cannot create edition URI, because edition key is missing from json.");
        }

        var key = keyElement.GetString();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidDataException("Cannot create edition URI, because edition key cannot be parsed.");
        }

        if (!EditionKeyRegex().IsMatch(key))
        {
            throw new InvalidDataException("Cannot create edition URI, because edition key is malformed.");
        }
        
        return new Uri($"https://openlibrary.org{key}.json", UriKind.Absolute);
    }

    private static BookMetadata ExtractMetaData(string editionContent, string searchContent, Guid bookId)
    {
        using var editionJson = JsonDocument.Parse(editionContent);

        string title = string.Empty;
        if (editionJson.RootElement.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String)
        {
            title = titleElement.GetString() ?? string.Empty;
        }

        int pageCount = -1;
        if (editionJson.RootElement.TryGetProperty("number_of_pages", out var pageCountElement) && pageCountElement.ValueKind == JsonValueKind.Number)
        {
            pageCount = pageCountElement.GetInt32();
        }

        string? publishedDate = null;
        if (editionJson.RootElement.TryGetProperty("publish_date", out var dateElement) && dateElement.ValueKind == JsonValueKind.String)
        {
            publishedDate = dateElement.GetString();
        }

        string? isbn10 = null;
        if (editionJson.RootElement.TryGetProperty("isbn_10", out var isbnElement)
            && isbnElement.ValueKind == JsonValueKind.Array
            && isbnElement.GetArrayLength() > 0)
        {
            isbn10 = isbnElement[0].GetString();
        }

        string? isbn13 = null;
        if (editionJson.RootElement.TryGetProperty("isbn_13", out isbnElement)
            && isbnElement.ValueKind == JsonValueKind.Array
            && isbnElement.GetArrayLength() > 0)
        {
            isbn13 = isbnElement[0].GetString();
        }

        List<string> authors = [];
        string language = string.Empty;
        using var searchJson = JsonDocument.Parse(searchContent);

        if (searchJson.RootElement.TryGetProperty("docs", out var docs)
            && docs.ValueKind == JsonValueKind.Array
            && docs.GetArrayLength() != 0)
        {
            authors = docs.EnumerateArray()
                .Where(x => x.TryGetProperty("author_name", out var auts) && auts.ValueKind == JsonValueKind.Array)
                .SelectMany(x => x.GetProperty("author_name").EnumerateArray().Select(y => y.GetString()))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList()!;
            language = docs.EnumerateArray()
                .Where(x => x.TryGetProperty("language", out var langElement) && langElement.ValueKind == JsonValueKind.Array && langElement.GetArrayLength() > 0)
                .SelectMany(x => x.GetProperty("language").EnumerateArray().Select(y => y.GetString()))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .FirstOrDefault(x => x == "eng")
                ?? string.Empty;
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

    private async Task<HttpResponseMessage> SendWithRetryAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; ++attempt)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HttpResponseMessage response;

            try
            {
                response = await _client.GetAsync(uri, cancellationToken);
            }
            catch (HttpRequestException) when (attempt < MAX_RETRIES)
            {
                await Task.Delay(GetRetryDelay(attempt), _timeProvider, cancellationToken);
                continue;
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested && attempt < MAX_RETRIES)
            {
                await Task.Delay(GetRetryDelay(attempt), _timeProvider, cancellationToken);
                continue;
            }

            if (!IsRetryableStatusCode(response.StatusCode) || attempt >= MAX_RETRIES)
            {
                return response;
            }

            var retryAfter = GetRetryAfter(response);
            response.Dispose();

            var exponentialDelay = GetRetryDelay(attempt);
            var actualDelay = retryAfter.HasValue && retryAfter.Value > exponentialDelay
                ? retryAfter.Value
                : exponentialDelay;

            await Task.Delay(actualDelay, _timeProvider, cancellationToken);
        }
    }

    private static bool IsRetryableStatusCode(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.RequestTimeout => true,
            HttpStatusCode.TooManyRequests => true,
            HttpStatusCode.InternalServerError => true,
            HttpStatusCode.BadGateway => true,
            HttpStatusCode.ServiceUnavailable => true,
            HttpStatusCode.GatewayTimeout => true,
            _ => false
        };
    }

    private static TimeSpan GetRetryDelay(int retryAttempt)
    {
        return TimeSpan.FromTicks(_initialRetryDelay.Ticks * (1L << retryAttempt));
    }

    private TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta.HasValue)
        {
            return retryAfter.Delta.Value > TimeSpan.Zero
                ? retryAfter.Delta.Value
                : TimeSpan.Zero;
        }

        if (retryAfter.Date.HasValue)
        {
            var delay = retryAfter.Date.Value - _timeProvider.GetUtcNow();
            return delay > TimeSpan.Zero
                ? delay
                : TimeSpan.Zero;
        }

        return null;
    }
}
