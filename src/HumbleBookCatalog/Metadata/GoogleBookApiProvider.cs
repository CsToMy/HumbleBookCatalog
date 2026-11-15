using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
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


    public async Task<BookMetadata> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        return null!;
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        var contents = new List<string>();
        for (int i = 0; i < books.Count; i = i + 50)
        {
            string textContent = CreateBatchTextContent(books, _apiKey, 50, i);
            using var requestContent = new StringContent(textContent, Encoding.UTF8);
            requestContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(BATCH_CONTENT_TYPE);
            requestContent.Headers.ContentType.Parameters.Add(
                new System.Net.Http.Headers.NameValueHeaderValue(
                    "boundary",
                    BATCH_BOUNDARY));

            var requestUri = new Uri("/batch", UriKind.Relative);

            using var response = await _client.PostAsync(requestUri, requestContent, cancellationToken);

            response.EnsureSuccessStatusCode();

            var responseBody = await response.Content.ReadAsStringAsync();
            if (responseBody is not null)
            {
                contents.Add(responseBody.Trim());
            }
        }

        var jsonTexts = new List<string>();
        foreach (var content in contents)
        {
            jsonTexts.AddRange(Regex.Split(content, @"--batch_[\w-]+(?:--)?", RegexOptions.CultureInvariant)
               .Select(p => p.Trim())
               .Select(p => (start: p.IndexOf('{'), end: p.LastIndexOf('}'), text: p))
               .Where(x => x.start >= 0 && x.end > x.start)
               .Select(x => x.text.Substring(x.start, x.end - x.start + 1)));
        }

        var metadata = ExtractMetadata(jsonTexts);
        return metadata.AsReadOnly();
    }

    private static List<BookMetadata> ExtractMetadata(List<string> jsonTexts)
    {
        var metadata = new List<BookMetadata>();

        foreach (var text in jsonTexts)
        {
            using var json = JsonDocument.Parse(text);

            if (json.RootElement.TryGetProperty("items", out var items) && items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var volumeInfo = items[0].GetProperty("volumeInfo");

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

            int? publishedYear = null;
            if (volumeInfo.TryGetProperty("publishedDate", out var pdElement) && pdElement.ValueKind == JsonValueKind.String)
            {
                publishedYear = int.Parse(pdElement.GetString()!);
            }

            var industryIds = volumeInfo.GetProperty("industryIdentifiers");
            string? isbn10 = null;
            string? isbn13 = null;
            if (industryIds.ValueKind == JsonValueKind.Array)
            {
                foreach (var id in industryIds.EnumerateArray())
                {
                    if (id.TryGetProperty("type", out var type)
                        && type.ValueKind == JsonValueKind.String
                        && type.GetString() == "ISBN_10")
                    {
                        isbn10 = id.GetProperty("identifier").GetString();
                    }

                    if (id.TryGetProperty("type", out type)
                        && type.ValueKind == JsonValueKind.String
                        && type.GetString() == "ISBN_13")
                    {
                        isbn13 = id.GetProperty("identifier").GetString();
                    }
                }
            }

            var bookMeta = new BookMetadata
            {
                Authors = authors,
                PageCount = pageCount,
                Description = description,
                PublishedYear = publishedYear,
                ISBN10 = isbn10,
                ISBN13 = isbn13,
                Title = title,
            };


            metadata.Add(bookMeta);
        }

        return metadata;
    }

    private static string CreateBatchTextContent(
        IReadOnlyList<Book> books,
        string apiKey,
        int amount,
        int offset)
    {
        var builder = new StringBuilder();

        for (int id = offset; id < (offset + amount); ++id)
        {
            builder.Append("--")
                .AppendLine(BATCH_BOUNDARY)
                .AppendLine("Content-Type: application/http")
                .Append("Content-ID: ")
                .AppendLine(string.Format("<HumbleBook{0}>", id))
                .AppendLine();

            builder.Append("GET ")
                .Append(CreateURI(books[id], apiKey))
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

    private static string CreateURI(Book book, string apiKey)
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

        return uriBuilder.Uri.PathAndQuery;
    }
}