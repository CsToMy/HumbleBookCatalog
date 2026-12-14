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

internal sealed class GoogleBookApiProvider(HttpClient client, string apiKey, TimeProvider? timeProvider = null) : IBookMetaDataProvider
{
    private readonly HttpClient _client = client is not null
        ? client
        : throw new ArgumentNullException("Http Client cannot be null.");
    private readonly string _apiKey = apiKey;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private static readonly TimeSpan _initialRetryDelay = TimeSpan.FromSeconds(1);

    public const string BATCH_BOUNDARY = "HUMBLE_BOOK";
    public const string BATCH_CONTENT_TYPE = "multipart/mixed";
    public const string BATCH_ENDPOINT = "/batch";
    public const int MAX_RETRIES = 3;

    public async Task<BookMetadata?> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);

        Uri uri = CreateURI(book, _apiKey);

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
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < MAX_RETRIES)
            {
                // HttpClient timeout. Explicit cancellation is not retried.
                await Task.Delay(GetRetryDelay(attempt), _timeProvider, cancellationToken);
                continue;
            }

            TimeSpan? retryAfter = null;
            bool shouldRetry = false;

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NoContent)
                {
                    return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    if (!IsRetryableStatusCode(response.StatusCode))
                    {
                        response.EnsureSuccessStatusCode();
                    }

                    if (attempt < MAX_RETRIES)
                    {
                        retryAfter = GetRetryAfter(response);
                        shouldRetry = true;
                    }
                    else
                    {
                        response.EnsureSuccessStatusCode();
                    }
                }
                else
                {
                    var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                    return ExtractMetadata(responseBody, book.BookId);
                }
            }

            if (shouldRetry)
            {
                var exponentialDelay = GetRetryDelay(attempt);
                var actualDelay = retryAfter.HasValue && retryAfter.Value > exponentialDelay
                    ? retryAfter.Value
                    : exponentialDelay;

                await Task.Delay(actualDelay, _timeProvider, cancellationToken);
            }
        }
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);

        if (books.Count == 0)
        {
            return Array.Empty<BookMetadata>();
        }

        var metadata = new List<BookMetadata>();
        var pendingBooks = books.ToDictionary(book => book.BookId);
        TimeSpan? nextRetryDelay = null;

        for (int attempt = 0; attempt <= MAX_RETRIES && pendingBooks.Count > 0; ++attempt)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (attempt > 0)
            {
                // response delay can overwrite the coded one
                var exponentialDelay = GetRetryDelay(attempt - 1);
                var actualDelay = nextRetryDelay.HasValue &&
                                  nextRetryDelay.Value > exponentialDelay
                    ? nextRetryDelay.Value
                    : exponentialDelay;

                await Task.Delay(actualDelay, _timeProvider, cancellationToken);
                nextRetryDelay = null;
            }

            var currentBooks = pendingBooks.Values.ToList();
            var retryBooks = new Dictionary<Guid, Book>();

            for (int i = 0; i < currentBooks.Count; i += 50)
            {
                var batch = currentBooks.Skip(i).Take(50).ToList();

                string textContent = CreateBatchTextContent(batch, _apiKey, batch.Count, 0);

                using var requestContent = new StringContent(textContent, Encoding.UTF8);

                requestContent.Headers.ContentType =
                    new MediaTypeHeaderValue(BATCH_CONTENT_TYPE);

                requestContent.Headers.ContentType.Parameters.Add(
                    new NameValueHeaderValue("boundary", BATCH_BOUNDARY));

                HttpResponseMessage? response = null;
                bool hasError = false;

                try
                {
                    response = await _client.PostAsync(BATCH_ENDPOINT, requestContent, cancellationToken);
                }
                catch (HttpRequestException)
                {
                    foreach (var book in batch)
                    {
                        retryBooks[book.BookId] = book;
                    }
                    hasError = true;

                    continue;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // HttpClient timeout.
                    foreach (var book in batch)
                    {
                        retryBooks[book.BookId] = book;
                    }
                    hasError = true;

                    continue;
                }
                finally
                {
                    if (hasError && response is not null)
                    {
                        response.Dispose();
                    }
                }

                string responseBody = string.Empty;
                string boundary = string.Empty;

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        if (!IsRetryableStatusCode(response.StatusCode))
                        {
                            response.EnsureSuccessStatusCode();
                        }

                        foreach (var book in batch)
                        {
                            retryBooks[book.BookId] = book;
                        }

                        var retryAfter = GetRetryAfter(response);

                        if (retryAfter.HasValue &&
                            (!nextRetryDelay.HasValue ||
                             retryAfter.Value > nextRetryDelay.Value))
                        {
                            nextRetryDelay = retryAfter.Value;
                        }

                        continue;
                    }

                    responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                    boundary = GetBoundary(response.Content.Headers.ContentType);
                }

                var parts = ParseBatchResponse(responseBody, boundary);

                var returnedIds = new HashSet<Guid>();
                foreach (var part in parts)
                {
                    if (!pendingBooks.TryGetValue(part.BookId, out var book))
                    {
                        throw new InvalidDataException($"Unexpected BookId in batch response: {part.BookId}.");
                    }

                    if (!returnedIds.Add(part.BookId))
                    {
                        throw new InvalidDataException($"Duplicate BookId in batch response: {part.BookId}.");
                    }

                    if (part.StatusCode == HttpStatusCode.OK)
                    {
                        var bookMetadata = ExtractMetadata(part.Body, book.BookId);

                        if (bookMetadata is not null)
                        {
                            metadata.Add(bookMetadata);
                        }

                        pendingBooks.Remove(part.BookId);
                    }
                    else if (IsRetryableStatusCode(part.StatusCode))
                    {
                        retryBooks[part.BookId] = book;

                        if (part.RetryAfter.HasValue && (!nextRetryDelay.HasValue || part.RetryAfter.Value > nextRetryDelay.Value))
                        {
                            nextRetryDelay = part.RetryAfter.Value;
                        }
                    }
                    else
                    {
                        pendingBooks.Remove(part.BookId);
                    }
                }

                foreach (var book in batch)
                {
                    if (!returnedIds.Contains(book.BookId))
                    {
                        retryBooks[book.BookId] = book;
                    }
                }
            }

            pendingBooks.Clear();

            foreach (var book in retryBooks)
            {
                pendingBooks.Add(book.Key, book.Value);
            }
        }

        return metadata.AsReadOnly();
    }

    /// <summary>
    /// Extracts book metadata from a Google Books API JSON response.
    /// </summary>
    /// <param name="jsonText">The JSON response returned by the Google Books API.</param>
    /// <param name="bookId">The unique identifier of the book associated with the response.</param>
    /// <returns>
    /// A <see cref="BookMetadata"/> instance if the response contains book information;
    /// otherwise, <see langword="null"/>.
    /// </returns>
    /// <exception cref="JsonException">
    /// The response contains invalid JSON or cannot be deserialized.
    /// </exception>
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

    /// <summary>
    /// Creates the request body for a Google Books batch API request.
    /// </summary>
    /// <param name="books">The books to include in the batch request.</param>
    /// <param name="apiKey">The Google Books API key used to build the request URIs.</param>
    /// <param name="amount">The maximum number of books to include in the request.</param>
    /// <param name="offset">The zero-based starting index in the book collection.</param>
    /// <returns>
    /// A string containing the multipart batch request body with the specified books.
    /// </returns>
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

    /// <summary>
    /// Creates the URI used to retrieve book information from the Google Books API.
    /// </summary>
    /// <param name="book">The book used to construct the search query.</param>
    /// <param name="apiKey">The Google Books API key.</param>
    /// <returns>The URI of the Google Books API request.</returns>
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

    private sealed record BatchResponsePart(Guid BookId, HttpStatusCode StatusCode, string Body, TimeSpan? RetryAfter);

    /// <summary>
    /// Parses the multipart response returned by the Google Books batch API.
    /// </summary>
    /// <param name="responseBody">The raw response body received from the batch API.</param>
    /// <param name="boundary">The MIME boundary used to separate individual response parts.</param>
    /// <returns>
    /// A read-only collection of parsed batch response parts, including their book identifiers,
    /// HTTP status codes, response bodies, and optional Retry-After values.
    /// </returns>
    /// <exception cref="InvalidDataException">
    /// The response contains malformed or incomplete MIME parts, invalid Content-ID headers,
    /// invalid HTTP status lines, or no valid response parts.
    /// </exception>
    private IReadOnlyList<BatchResponsePart> ParseBatchResponse(string responseBody, string boundary)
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
                throw new InvalidDataException("Invalid Google Books batch response: missing Content-ID header.");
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

            if (!statusMatch.Success || !int.TryParse(statusMatch.Groups["status"].Value, out int statusCode))
            {
                throw new InvalidDataException($"Invalid Google Books batch response HTTP status line: '{statusLine}'.");
            }

            string nestedResponse = content[(statusLineEnd + 1)..];
            int bodySeparator = nestedResponse.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int bodySeparatorLength = 4;

            if (bodySeparator < 0)
            {
                bodySeparator = nestedResponse.IndexOf("\n\n", StringComparison.Ordinal);
                bodySeparatorLength = 2;
            }

            string nestedHeaders;
            string body;

            if (bodySeparator < 0)
            {
                if (statusCode is >= 200 and < 300)
                {
                    throw new InvalidDataException("Invalid Google Books batch response: missing HTTP header separator.");
                }

                nestedHeaders = nestedResponse.Trim();
                body = string.Empty;
            }
            else
            {
                nestedHeaders = nestedResponse[..bodySeparator];
                body = nestedResponse[
                    (bodySeparator + bodySeparatorLength)..].Trim();
            }

            string? retryAfterValue = nestedHeaders
                .Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line =>
                    line.StartsWith(
                        "Retry-After:",
                        StringComparison.OrdinalIgnoreCase))
                ?["Retry-After:".Length..]
                .Trim();

            TimeSpan? retryAfter = ParseRetryAfter(retryAfterValue);
            results.Add(new BatchResponsePart(bookId, (HttpStatusCode)statusCode, body, retryAfter));
        }

        if (results.Count == 0)
        {
            throw new InvalidDataException("Google Books batch response did not contain any valid response parts.");
        }

        return results.AsReadOnly();
    }

    /// <summary>
    /// Extracts the MIME boundary from the Content-Type header of a batch API response.
    /// </summary>
    /// <param name="contentType">The Content-Type header returned by the batch API.</param>
    /// <returns>The MIME boundary used to separate individual response parts.</returns>
    /// <exception cref="InvalidOperationException">
    /// The content type is missing, is not multipart/mixed, or does not contain a valid boundary.
    /// </exception>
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

    /// <summary>
    /// Determines whether an HTTP status code represents a temporary error that can be retried.
    /// </summary>
    /// <param name="statusCode">The HTTP status code returned by the API.</param>
    /// <returns>
    /// <see langword="true"/> if the status code is request timeout, too many requests,
    /// internal server error, bad gateway, service unavailable, or gateway timeout;
    /// otherwise, <see langword="false"/>.
    /// </returns>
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

    /// <summary>
    /// Calculates the exponential backoff delay for a retry attempt.
    /// </summary>
    /// <param name="retryAttempt">The zero-based retry attempt number.</param>
    /// <returns>
    /// The delay before the next retry, starting at one second and doubling
    /// with each subsequent attempt.
    /// </returns>
    private static TimeSpan GetRetryDelay(int retryAttempt)
    {
        return TimeSpan.FromTicks(_initialRetryDelay.Ticks * (long)Math.Pow(2, retryAttempt));
    }

    /// <summary>
    /// Retrieves the retry delay specified in the Retry-After HTTP response header.
    /// </summary>
    /// <param name="response">The HTTP response containing the Retry-After header.</param>
    /// <returns>
    /// The requested delay, or <see langword="null"/> if the header is missing or invalid.
    /// Past dates and non-positive delays are treated as zero.
    /// </returns>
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

    /// <summary>
    /// Parses a Retry-After header value into a time interval.
    /// </summary>
    /// <param name="value">The Retry-After header value, expressed as seconds or an HTTP date.</param>
    /// <returns>
    /// The calculated retry delay, or <see langword="null"/> if the value is missing or invalid.
    /// Past dates and negative values are treated as zero.
    /// </returns>
    private TimeSpan? ParseRetryAfter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (int.TryParse(value, out int seconds))
        {
            return seconds >= 0
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.Zero;
        }

        if (DateTimeOffset.TryParse(
            value,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal,
            out var date))
        {
            var delay = date - _timeProvider.GetUtcNow();

            return delay > TimeSpan.Zero
                ? delay
                : TimeSpan.Zero;
        }

        return null;
    }
}