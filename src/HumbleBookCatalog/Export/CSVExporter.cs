using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Export;

internal sealed class CSVExporter : ICatalogExporter
{
    private readonly string _path;
    private readonly string _sep;

    private const string AuthorsSeparator = "; ";

    public CSVExporter(string path, string separator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = path;
        _sep = !string.IsNullOrWhiteSpace(separator)
            ? separator
            : ";";
    }

    public async Task Export(IReadOnlyList<CatalogEntry> catalogEntries, CancellationToken cancellationToken)
    {
        StringBuilder contentBuilder = new();
        contentBuilder.Append(nameof(Book.BookId)).Append(_sep)
            .Append(nameof(Book.Title)).Append(_sep)
            .Append(nameof(Book.Publisher)).Append(_sep)
            .Append(nameof(BookMetadata.Authors)).Append(_sep)
            .Append(nameof(BookMetadata.ISBN10)).Append(_sep)
            .Append(nameof(BookMetadata.ISBN13)).Append(_sep)
            .Append(nameof(BookMetadata.Language)).Append(_sep)
            .Append(nameof(BookMetadata.PageCount)).Append(_sep)
            .Append(nameof(BookMetadata.PublishedDate)).Append(_sep)
            .AppendLine(nameof(BookMetadata.Description));

        foreach (CatalogEntry entry in catalogEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string authors = entry.Metadata?.Authors is { } authorList
                ? string.Join(AuthorsSeparator, authorList)
                : string.Empty;

            contentBuilder.Append(entry.Book.BookId).Append(_sep)
                .Append(EscapeCsvField(entry.Book.Title)).Append(_sep)
                .Append(EscapeCsvField(entry.Book.Publisher)).Append(_sep)
                .Append(EscapeCsvField(authors)).Append(_sep)
                .Append(EscapeCsvField(entry.Metadata?.ISBN10)).Append(_sep)
                .Append(EscapeCsvField(entry.Metadata?.ISBN13)).Append(_sep)
                .Append(EscapeCsvField(entry.Metadata?.Language)).Append(_sep)
                .Append(EscapeCsvField(entry.Metadata?.PageCount.ToString(CultureInfo.InvariantCulture))).Append(_sep)
                .Append(EscapeCsvField(entry.Metadata?.PublishedDate)).Append(_sep)
                .AppendLine(EscapeCsvField(entry.Metadata?.Description));
        }

        await File.WriteAllTextAsync(_path, contentBuilder.ToString(), cancellationToken);
    }

    private string EscapeCsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool requiresQuoting =
            value.Contains(_sep, StringComparison.Ordinal) ||
            value.Contains('"') ||
            value.Contains('\\r') ||
            value.Contains('\\n');

        if (!requiresQuoting)
        {
            return value;
        }

        return $"\\\"{value.Replace("\\\"", "\\\"\\\"")}\\\"";
    }
}
