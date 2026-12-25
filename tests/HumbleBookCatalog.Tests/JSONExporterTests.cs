using HumbleBookCatalog.Export;
using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class JSONExporterTests
{
    [Test]
    public async Task ExportWritesValidJsonWithCatalogRoot()
    {
        string content = await ExportAndReadAsync([]);

        using JsonDocument document = JsonDocument.Parse(content);

        Assert.That(document.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Object));
        Assert.That(document.RootElement.GetProperty("catalog").ValueKind, Is.EqualTo(JsonValueKind.Array));
    }

    [Test]
    public async Task ExportWritesEmptyCatalogArrayWhenCatalogIsEmpty()
    {
        string content = await ExportAndReadAsync([]);

        using JsonDocument document = JsonDocument.Parse(content);

        Assert.That(document.RootElement.GetProperty("catalog").GetArrayLength(), Is.Zero);
    }

    [Test]
    public async Task ExportWritesSingleCatalogEntry()
    {
        CatalogEntry entry = CreateEntry(title: "Clean Code");

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement exportedEntry = document.RootElement.GetProperty("catalog")[0];

        Assert.That(exportedEntry.GetProperty("book").GetProperty("bookId").GetGuid(), Is.EqualTo(entry.Book.BookId));
        Assert.That(exportedEntry.GetProperty("book").GetProperty("title").GetString(), Is.EqualTo("Clean Code"));
    }

    [Test]
    public async Task ExportWritesMultipleCatalogEntries()
    {
        CatalogEntry first = CreateEntry(title: "Clean Code");
        CatalogEntry second = CreateEntry(title: "The Pragmatic Programmer");

        string content = await ExportAndReadAsync([first, second]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement catalog = document.RootElement.GetProperty("catalog");

        Assert.That(catalog.GetArrayLength(), Is.EqualTo(2));
        Assert.That(catalog[0].GetProperty("book").GetProperty("title").GetString(), Is.EqualTo("Clean Code"));
        Assert.That(catalog[1].GetProperty("book").GetProperty("title").GetString(), Is.EqualTo("The Pragmatic Programmer"));
    }

    [Test]
    public async Task ExportUsesCamelCasePropertyNames()
    {
        string content = await ExportAndReadAsync([CreateEntry(metadata: CreateMetadata())]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement entry = document.RootElement.GetProperty("catalog")[0];

        Assert.That(entry.TryGetProperty("book", out _), Is.True);
        Assert.That(entry.TryGetProperty("metadata", out _), Is.True);
        Assert.That(entry.GetProperty("book").TryGetProperty("bookId", out _), Is.True);
        Assert.That(entry.GetProperty("metadata").TryGetProperty("isbn10", out _), Is.True);
        Assert.That(entry.GetProperty("metadata").TryGetProperty("publishedDate", out _), Is.True);
        Assert.That(entry.GetProperty("metadata").TryGetProperty("pageCount", out _), Is.True);
    }

    [Test]
    public async Task ExportWritesAuthorsAsJsonArray()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            authors: ["Robert C. Martin", "Michael Feathers", "Kent Beck"]));

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement authors = document.RootElement.GetProperty("catalog")[0]
            .GetProperty("metadata").GetProperty("authors");

        Assert.That(authors.ValueKind, Is.EqualTo(JsonValueKind.Array));
        Assert.That(authors.GetArrayLength(), Is.EqualTo(3));
        Assert.That(authors[0].GetString(), Is.EqualTo("Robert C. Martin"));
        Assert.That(authors[1].GetString(), Is.EqualTo("Michael Feathers"));
        Assert.That(authors[2].GetString(), Is.EqualTo("Kent Beck"));
    }

    [Test]
    public async Task ExportPreservesIsbnValuesAsStrings()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            isbn10: "0132350882",
            isbn13: "9780132350884"));

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement metadata = document.RootElement.GetProperty("catalog")[0].GetProperty("metadata");

        Assert.That(metadata.GetProperty("isbn10").ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(metadata.GetProperty("isbn10").GetString(), Is.EqualTo("0132350882"));
        Assert.That(metadata.GetProperty("isbn13").ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(metadata.GetProperty("isbn13").GetString(), Is.EqualTo("9780132350884"));
    }

    [Test]
    public async Task ExportWritesNullForUnavailableOptionalValues()
    {
        CatalogEntry entry = CreateEntry(
            publisher: null,
            metadata: CreateMetadata(
                isbn10: null,
                isbn13: null,
                publishedDate: null,
                description: null));

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement exportedEntry = document.RootElement.GetProperty("catalog")[0];
        JsonElement metadata = exportedEntry.GetProperty("metadata");

        Assert.That(exportedEntry.GetProperty("book").GetProperty("publisher").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(metadata.GetProperty("isbn10").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(metadata.GetProperty("isbn13").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(metadata.GetProperty("publishedDate").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(metadata.GetProperty("description").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public async Task ExportWritesNullMetadataWhenMetadataIsUnavailable()
    {
        CatalogEntry entry = CreateEntry(metadata: null);

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement exportedEntry = document.RootElement.GetProperty("catalog")[0];

        Assert.That(exportedEntry.GetProperty("metadata").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public async Task ExportUsesIndentedFormatting()
    {
        string content = await ExportAndReadAsync([CreateEntry()]);

        Assert.That(content, Does.Contain(Environment.NewLine));
        Assert.That(content, Does.Contain("  \"catalog\""));
        Assert.That(content, Does.Contain("    \"book\""));
    }

    [Test]
    public async Task ExportPreservesUnicodeCharacters()
    {
        CatalogEntry entry = CreateEntry(
            title: "Árvíztűrő tükörfúrógép – 東京",
            metadata: CreateMetadata(description: "Zażółć gęślą jaźń – Привет – こんにちは"));

        string content = await ExportAndReadAsync([entry]);

        using JsonDocument document = JsonDocument.Parse(content);
        JsonElement exportedEntry = document.RootElement.GetProperty("catalog")[0];

        Assert.That(exportedEntry.GetProperty("book").GetProperty("title").GetString(), Is.EqualTo("Árvíztűrő tükörfúrógép – 東京"));
        Assert.That(exportedEntry.GetProperty("metadata").GetProperty("description").GetString(), Is.EqualTo("Zażółć gęślą jaźнь – Привет – こんにちは"));
    }

    [Test]
    public async Task ExportCreatesFileAtSpecifiedPath()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.json");
            JSONExporter exporter = new(path);

            await exporter.Export([CreateEntry()], CancellationToken.None);

            Assert.That(File.Exists(path), Is.True);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ExportOverwritesExistingFile()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.json");
            await File.WriteAllTextAsync(path, "old content");

            JSONExporter exporter = new(path);
            await exporter.Export([CreateEntry(title: "New content")], CancellationToken.None);

            string content = await File.ReadAllTextAsync(path);

            Assert.That(content, Does.Not.Contain("old content"));
            Assert.That(content, Does.Contain("New content"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportThrowsWhenCancellationIsRequested()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.json");
            JSONExporter exporter = new(path);
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(
                () => exporter.Export([CreateEntry()], cancellation.Token));

            Assert.That(File.Exists(path), Is.False);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConstructorThrowsWhenPathIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new JSONExporter(null!));
    }

    [TestCase("")]
    [TestCase(" ")]
    public void ConstructorThrowsWhenPathIsWhiteSpace(string path)
    {
        Assert.Throws<ArgumentException>(() => new JSONExporter(path));
    }

    private static async Task<string> ExportAndReadAsync(IReadOnlyList<CatalogEntry> entries)
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.json");
            JSONExporter exporter = new(path);

            await exporter.Export(entries, CancellationToken.None);

            return await File.ReadAllTextAsync(path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "HumbleBookCatalogTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static CatalogEntry CreateEntry(
        string title = "Test Book",
        string? publisher = "Test Publisher",
        BookMetadata? metadata = null) =>
        new()
        {
            Book = new Book
            {
                BookId = Guid.NewGuid(),
                Title = title,
                Publisher = publisher
            },
            Metadata = metadata
        };

    private static BookMetadata CreateMetadata(
        IReadOnlyList<string>? authors = null,
        string? isbn10 = "0132350882",
        string? isbn13 = "9780132350884",
        string language = "en",
        int pageCount = 464,
        string? publishedDate = "2008",
        string? description = "Test description") =>
        new()
        {
            Authors = authors is null ? ["Test Author"] : authors,
            ISBN10 = isbn10,
            ISBN13 = isbn13,
            Language = language,
            PageCount = pageCount,
            PublishedDate = publishedDate,
            Description = description,
            Title = "Metadata Title",
            BookId = Guid.NewGuid()
        };
}
