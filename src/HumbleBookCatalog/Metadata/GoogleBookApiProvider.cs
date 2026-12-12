using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Metadata;

internal sealed class GoogleBookApiProvider(HttpClient client, string apiKey) : IBookMetaDataProvider
{
    private readonly HttpClient _client = client;
    private readonly string _apiKey = apiKey;

    public const string BATCH_BOUNDARY = "HUMBLE_BOOK";
    public const string BATCH_CONTENT_TYPE = "multipart/mixed";
    public const string BATCH_ENDPOINT = "/batch";

    public async Task<BookMetadata?> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);

        Uri uri = CreateURI(book, _apiKey);

        using var response = await _client.GetAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        return ExtractMetadata(responseBody, book.BookId);
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);

        List<BookMetadata> metadata = [];

        for (int i = 0; i < books.Count; i += 50)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string textContent = CreateBatchTextContent(books, _apiKey, 50, i);

            using var requestContent = new StringContent(textContent, Encoding.UTF8);

            requestContent.Headers.ContentType = new MediaTypeHeaderValue(BATCH_CONTENT_TYPE);
             
            requestContent.Headers.ContentType.Parameters.Add(new NameValueHeaderValue("boundary", BATCH_BOUNDARY));

            using var response = await _client.PostAsync(
                BATCH_ENDPOINT,
                requestContent,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            string boundary = GetBoundary(response.Content.Headers.ContentType);

            var parts = ParseBatchResponse(responseBody, boundary);

            foreach (var part in parts)
            {
                if (part.StatusCode != HttpStatusCode.OK)
                {
                    throw new HttpRequestException(
                        $"Google Books batch request failed for BookId {part.BookId}. " +
                        $"HTTP status: {(int)part.StatusCode} ({part.StatusCode}).",
                        null,
                        part.StatusCode);
                }

                var bookMetadata = ExtractMetadata(part.Body, part.BookId);

                if (bookMetadata is not null)
                {
                    metadata.Add(bookMetadata);
                }
            }
        }

        return metadata.AsReadOnly();
    }

    private static BookMetadata? ExtractMetadata(string jsonText, Guid bookId)
    {
        using var json = JsonDocument.Parse(jsonText);

        if (!json.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
        {
            return null;
        }

        if (!items[0].TryGetProperty("volumeInfo", out var volumeInfo) || volumeInfo.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string title = string.Empty;
        if (volumeInfo.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String)
        {
            title = titleElement.GetString()!;
        }

        string[] authors = [];
        if (volumeInfo.TryGetProperty("authors", out var authorsElement)
            && authorsElement.ValueKind == JsonValueKind.Array)
        {
            authors = authorsElement.Deserialize<string[]>() ?? [];
        }

        string? description = null;
        if (volumeInfo.TryGetProperty("description", out var descriptionElement)
            && descriptionElement.ValueKind == JsonValueKind.String)
        {
            description = descriptionElement.GetString();
        }

        int pageCount = 0;
        if (volumeInfo.TryGetProperty("pageCount", out var pageCountElement) && pageCountElement.ValueKind == JsonValueKind.Number)
        {
            pageCount = pageCountElement.GetInt32();
        }

        string? publishedDate = null;
        if (volumeInfo.TryGetProperty("publishedDate", out var pdElement) && pdElement.ValueKind == JsonValueKind.String)
        {
            publishedDate = pdElement.GetString();
        }

        string language = string.Empty;
        if (volumeInfo.TryGetProperty("language", out var langProp) && langProp.ValueKind == JsonValueKind.String)
        {
            language = langProp.GetString() ?? "UNKNOWN";
        }

        string? isbn10 = null;
        string? isbn13 = null;
        if (volumeInfo.TryGetProperty("industryIdentifiers", out var industryIds) && industryIds.ValueKind == JsonValueKind.Array)
        {
            foreach (var id in industryIds.EnumerateArray())
            {
                if (!id.TryGetProperty("type", out var type)
                    || type.ValueKind != JsonValueKind.String
                    || !id.TryGetProperty("identifier", out var identifier)
                    || identifier.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string? identifierValue = identifier.GetString();

                if (type.GetString() == "ISBN_10")
                {
                    isbn10 = identifierValue;
                }
                else if (type.GetString() == "ISBN_13")
                {
                    isbn13 = identifierValue;
                }
            }
        }

        var bookMeta = new BookMetadata
        {
            BookId = bookId,
            Authors = authors,
            PageCount = pageCount,
            Description = description,
            PublishedDate = publishedDate,
            ISBN10 = isbn10,
            ISBN13 = isbn13,
            Title = title,
            Language = language,
        };

        return bookMeta;
    }

    private static string CreateBatchTextContent(
        IReadOnlyList<Book> books,
        string apiKey,
        int amount,
        int offset)
    {
        var builder = new StringBuilder();
        int end = Math.Min(offset + amount, books.Count);

        for (int i = offset; i < end; ++i)
        {
            var book = books[i];

            builder.Append("--")
                .AppendLine(BATCH_BOUNDARY)
                .AppendLine("Content-Type: application/http")
                .Append("Content-ID: <HumbleBook_")
                .Append(book.BookId.ToString("N"))
                .AppendLine(">")
                .AppendLine();

            builder.Append("GET ")
                .Append(CreateURI(book, apiKey).PathAndQuery)
                .AppendLine(" HTTP/1.1")
                .AppendLine();
        }

        builder.Append("--")
            .Append(BATCH_BOUNDARY)
            .Append("--");

        return builder
            .ToString()
            .Replace("\r\n", "\n")
            .Replace("\n", "\r\n");
    }

    private static Uri CreateURI(Book book, string apiKey)
    {
        var searchQuery = $"intitle:{book.Title}";

        if (!string.IsNullOrWhiteSpace(book.Publisher))
        {
            searchQuery += $" inpublisher:{book.Publisher}";
        }

        var query = string.Join("&",
            $"q={Uri.EscapeDataString(searchQuery)}",
            "maxResults=1",
            "printType=books",
            $"key={Uri.EscapeDataString(apiKey)}");

        var uriBuilder = new UriBuilder(
            "https",
            "books.googleapis.com")
        {
            Path = "/books/v1/volumes",
            Query = query
        };

        return uriBuilder.Uri;
    }

    private sealed record BatchResponsePart(Guid BookId, HttpStatusCode StatusCode, string Body);

    private static IReadOnlyList<BatchResponsePart> ParseBatchResponse(string responseBody, string boundary)
    {
        var delimiter = $"--{boundary}";

        var rawParts = Regex.Split(
            responseBody,
            $@"(?m)^[ \t]*{Regex.Escape(delimiter)}(?:--)?[ \t]*\r?$");

        List<BatchResponsePart> results = [];

        foreach (var rawPart in rawParts)
        {
            var part = rawPart.Trim('\r', '\n');

            if (string.IsNullOrWhiteSpace(part))
            {
                continue;
            }

            int separatorIndex = part.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int separatorLength = 4;

            if (separatorIndex < 0)
            {
                separatorIndex = part.IndexOf("\n\n", StringComparison.Ordinal);
                separatorLength = 2;
            }

            if (separatorIndex < 0)
            {
                throw new InvalidDataException("Invalid Google Books batch response: missing MIME header separator.");
            }

            string headers = part[..separatorIndex];
            string content = part[(separatorIndex + separatorLength)..];

            var contentIdLine = headers
                .Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line =>
                    line.StartsWith("Content-ID:", StringComparison.OrdinalIgnoreCase));

            if (contentIdLine is null)
            {
                continue;
            }

            if (contentIdLine is null)
            {
                throw new InvalidDataException(
                    "Invalid Google Books batch response: missing Content-ID header.");
            }

            string contentId = contentIdLine["Content-ID:".Length..].Trim();

            if (contentId.StartsWith("<") && contentId.EndsWith(">"))
            {
                contentId = contentId[1..^1];
            }

            if (contentId.StartsWith("response-", StringComparison.OrdinalIgnoreCase))
            {
                contentId = contentId["response-".Length..];
            }

            const string idPrefix = "HumbleBook_";

            if (!contentId.StartsWith(idPrefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(contentId[idPrefix.Length..], "N", out var bookId))
            {
                throw new InvalidDataException($"Invalid Google Books batch response Content-ID: '{contentId}'.");
            }

            string idValue = contentId[idPrefix.Length..];

            int statusLineEnd = content.IndexOf('\n');
            if (statusLineEnd < 0)
            {
                throw new InvalidDataException("Invalid Google Books batch response: missing HTTP status line.");
            }

            string statusLine = content[..statusLineEnd].Trim();

            var statusMatch = Regex.Match(
                statusLine,
                @"^HTTP/\d(?:\.\d)?\s+(?<status>\d{3})(?:\s|$)",
                RegexOptions.CultureInvariant);

            if (!statusMatch.Success
                || !int.TryParse(statusMatch.Groups["status"].Value, out int statusCode))
            {
                throw new InvalidDataException($"Invalid Google Books batch response HTTP status line: '{statusLine}'.");
            }

            string nestedResponse = content[(statusLineEnd + 1)..];
            int bodySeparator = nestedResponse.IndexOf(
                "\r\n\r\n", StringComparison.Ordinal);

            int bodySeparatorLength = 4;
            if (bodySeparator < 0)
            {
                bodySeparator = nestedResponse.IndexOf(
                    "\n\n", StringComparison.Ordinal);

                bodySeparatorLength = 2;
            }

            string body = bodySeparator >= 0
                ? nestedResponse[(bodySeparator + bodySeparatorLength)..].Trim()
                : string.Empty;

            results.Add(new BatchResponsePart(bookId, (HttpStatusCode)statusCode, body));
        }

        if (results.Count == 0)
        {
            throw new InvalidDataException("Google Books batch response did not contain any valid response parts.");
        }

        return results.AsReadOnly();
    }

    private static string GetBoundary(MediaTypeHeaderValue? contentType)
    {
        if (contentType is null ||
            !string.Equals(
                contentType.MediaType,
                "multipart/mixed",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid Google Books batch response content type.");
        }

        var boundaryParameter = contentType.Parameters
            .FirstOrDefault(p => p.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase));

        var boundary = boundaryParameter?.Value?.Trim('"');
        if (string.IsNullOrWhiteSpace(boundary))
        {
            throw new InvalidOperationException("Missing boundary in Google Books batch response.");
        }

        return boundary;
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

    private static void ProcessBatchParts(IReadOnlyList<BatchResponsePart> parts, IDictionary<Guid, Book> pendingBooks, ICollection<BookMetadata> metadata, ICollection<Book> retryBooks)
    {
        foreach (var part in parts)
        {
            if (!pendingBooks.ContainsKey(part.BookId))
            {
                throw new InvalidDataException($"Unexpected or duplicate BookId in batch response: {part.BookId}.");
            }

            if ((int)part.StatusCode is >= 200 and < 300)
            {
                var book = pendingBooks[part.BookId];

                var bookMetadata = ExtractMetadata(part.Body, book.BookId);

                if (bookMetadata is not null)
                {
                    metadata.Add(bookMetadata);
                }

                pendingBooks.Remove(part.BookId);
            }
            else if (IsRetryableStatusCode(part.StatusCode))
            {
                retryBooks.Add(pendingBooks[part.BookId]);
                pendingBooks.Remove(part.BookId);
            }
            else
            {
                pendingBooks.Remove(part.BookId);
            }

            foreach (var book in pendingBooks.Values)
            {
                retryBooks.Add(book);
            }

            pendingBooks.Clear();
        }
    }
}