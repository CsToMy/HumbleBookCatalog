using HumbleBookCatalog.Export;
using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class CSVExporterTests
{
    private static readonly string NewLine = Environment.NewLine;

    [Test]
    public async Task ExportWritesHeaderWithExpectedColumnNamesAndOrder()
    {
        string content = await ExportAndReadAsync([]);

        Assert.That(content, Is.EqualTo(
            "BookId,Title,Publisher,Authors,ISBN10,ISBN13,Language,PageCount,PublishedDate,Description" + NewLine));
    }

    [Test]
    public async Task ExportWritesOnlyHeaderWhenCatalogIsEmpty()
    {
        string content = await ExportAndReadAsync([]);

        Assert.That(content.Split(NewLine, StringSplitOptions.RemoveEmptyEntries), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task ExportWritesSingleBook()
    {
        CatalogEntry entry = CreateEntry(title: "Clean Code");

        string content = await ExportAndReadAsync([entry]);
        string[] lines = GetLines(content);

        Assert.That(lines, Has.Length.EqualTo(2));
        Assert.That(lines[1], Does.StartWith(entry.Book.BookId.ToString() + ",Clean Code,"));
    }

    [Test]
    public async Task ExportWritesMultipleBooksAsSeparateRecords()
    {
        CatalogEntry first = CreateEntry(title: "Clean Code");
        CatalogEntry second = CreateEntry(title: "The Pragmatic Programmer");

        string content = await ExportAndReadAsync([first, second]);

        Assert.That(GetLines(content), Has.Length.EqualTo(3));
        Assert.That(content, Does.Contain(first.Book.BookId.ToString()));
        Assert.That(content, Does.Contain(second.Book.BookId.ToString()));
    }

    [Test]
    public async Task ExportWritesExactlyTenColumnsForEveryRecord()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata());

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields, Has.Length.EqualTo(10));
    }

    [Test]
    public async Task ExportDoesNotQuoteSimpleText()
    {
        CatalogEntry entry = CreateEntry(title: "Clean Code", publisher: "Prentice Hall");

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain(",Clean Code,Prentice Hall,"));
    }

    [TestCase("Title")]
    [TestCase("Publisher")]
    [TestCase("Authors")]
    [TestCase("ISBN10")]
    [TestCase("ISBN13")]
    [TestCase("Language")]
    [TestCase("PublishedDate")]
    [TestCase("Description")]
    public async Task ExportQuotesTextFieldsContainingSeparator(string fieldName)
    {
        const string value = "Part one, Part two";
        CatalogEntry entry = CreateEntryWithTextField(fieldName, value);

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("\"" + value + "\""));
    }

    [Test]
    public async Task ExportDoublesQuotesInsideText()
    {
        CatalogEntry entry = CreateEntry(title: "He said \"Hello\"");

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("\"He said \"\"Hello\"\"\""));
    }

    [Test]
    public async Task ExportDoublesMultipleConsecutiveQuotes()
    {
        CatalogEntry entry = CreateEntry(title: "A\"\"\"B");

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("\"A\"\"\"\"\"\"B\""));
    }

    [TestCase("First line\nSecond line")]
    [TestCase("First line\rSecond line")]
    [TestCase("First line\r\nSecond line")]
    public async Task ExportQuotesTextContainingLineBreaks(string description)
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(description: description));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(content, Does.Contain("\"" + description + "\""));
    }

    [Test]
    public async Task ExportLeavesEmptyStringAsEmptyField()
    {
        CatalogEntry entry = CreateEntry(title: string.Empty);

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain(",,"));
    }

    [Test]
    public async Task ExportWritesEmptyFieldForNullPublisher()
    {
        CatalogEntry entry = CreateEntry(publisher: null);

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[2], Is.Empty);
    }

    [Test]
    public async Task ExportLeavesNullMetadataFieldsAsEmptyFields()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            isbn10: null,
            isbn13: null,
            publishedDate: null,
            description: null));

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[4], Is.Empty);
        Assert.That(fields[5], Is.Empty);
        Assert.That(fields[8], Is.Empty);
        Assert.That(fields[9], Is.Empty);
    }

    [Test]
    public async Task ExportUsesMultiCharacterSeparator()
    {
        CatalogEntry entry = CreateEntry(title: "C# || .NET");

        string content = await ExportAndReadAsync([entry], "||");

        Assert.That(content, Does.Contain("\"C# || .NET\""));
        Assert.That(GetLines(content)[0].Split("||"), Has.Length.EqualTo(10));
        Assert.That(GetLines(content)[1], Does.StartWith(entry.Book.BookId + "||\"C# || .NET\"||"));
    }

    [TestCase(null, ";")]
    [TestCase("", ";")]
    [TestCase(" ", ";")]
    [TestCase("\t", ";")]
    public async Task ExportUsesSemicolonWhenSeparatorIsNullOrWhiteSpace(string? separator, string expectedSeparator)
    {
        CatalogEntry entry = CreateEntry(title: "Clean Code");

        string content = await ExportAndReadAsync([entry], separator!);

        Assert.That(GetLines(content)[0], Does.Contain(expectedSeparator));
        Assert.That(GetLines(content)[1].Split(expectedSeparator), Has.Length.EqualTo(10));
    }

    [Test]
    public async Task ExportWritesSingleAuthorWithoutAuthorsSeparator()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: ["Robert C. Martin"]));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("Robert C. Martin"));
        Assert.That(GetLines(content)[1], Does.Not.Contain(CSVExporter.AUTHORS_SEPARATOR));
    }

    [Test]
    public async Task ExportSeparatesMultipleAuthorsWithAuthorsSeparator()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            authors: ["Robert C. Martin", "Michael Feathers", "Kent Beck"]));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("Robert C. Martin; Michael Feathers; Kent Beck"));
    }

    [Test]
    public async Task ExportQuotesAuthorsWhenAuthorsSeparatorMatchesCsvSeparator()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: ["Author One", "Author Two"]));

        string content = await ExportAndReadAsync([entry], ";");

        Assert.That(GetLines(content)[1], Does.Contain("\"Author One; Author Two\""));
    }

    [Test]
    public async Task ExportWritesEmptyFieldForEmptyAuthorsList()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: []));

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[3], Is.Empty);
    }

    [Test]
    public async Task ExportWritesEmptyFieldForNullAuthorsList()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata() with { Authors = null! });

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[3], Is.Empty);
    }

    [Test]
    public async Task ExportEscapesAuthorsContainingCsvSeparator()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: ["Doe, John", "Jane Doe"]));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("\"Doe, John; Jane Doe\""));
    }

    [Test]
    public async Task ExportEscapesQuotesInsideAuthorNames()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: ["John \"Johnny\" Doe"]));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(GetLines(content)[1], Does.Contain("\"John \"\"Johnny\"\" Doe\""));
    }

    [Test]
    public async Task ExportEscapesLineBreaksInsideAuthorNames()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(authors: ["John\nDoe", "Jane Doe"]));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(content, Does.Contain("\"John\nDoe; Jane Doe\""));
    }

    [Test]
    public async Task ExportWritesEmptyMetadataColumnsWhenMetadataIsNull()
    {
        CatalogEntry entry = CreateEntry(metadata: null);

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields, Has.Length.EqualTo(10));
        Assert.That(fields[3..], Is.All.Empty);
    }

    [Test]
    public async Task ExportWritesAllMetadataFieldsWhenMetadataIsProvided()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            authors: ["Author One", "Author Two"],
            isbn10: "0132350882",
            isbn13: "9780132350884",
            language: "en",
            pageCount: 464,
            publishedDate: "2008",
            description: "A complete description"));

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields, Has.Length.EqualTo(10));
        Assert.That(fields[3], Is.EqualTo("Author One; Author Two"));
        Assert.That(fields[4], Is.EqualTo("0132350882"));
        Assert.That(fields[5], Is.EqualTo("9780132350884"));
        Assert.That(fields[6], Is.EqualTo("en"));
        Assert.That(fields[7], Is.EqualTo("464"));
        Assert.That(fields[8], Is.EqualTo("2008"));
        Assert.That(fields[9], Is.EqualTo("A complete description"));
    }

    [TestCase("ISBN10")]
    [TestCase("ISBN13")]
    [TestCase("PublishedDate")]
    [TestCase("Description")]
    [TestCase("Language")]
    public async Task ExportWritesEmptyFieldWhenOptionalMetadataPropertyIsNull(string propertyName)
    {
        BookMetadata metadata = CreateMetadata();

        metadata = propertyName switch
        {
            "ISBN10" => metadata with { ISBN10 = null },
            "ISBN13" => metadata with { ISBN13 = null },
            "PublishedDate" => metadata with { PublishedDate = null },
            "Description" => metadata with { Description = null },
            "Language" => metadata with { Language = null! },
            _ => throw new ArgumentOutOfRangeException(nameof(propertyName))
        };

        CatalogEntry entry = CreateEntry(metadata: metadata);

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        int fieldIndex = propertyName switch
        {
            "ISBN10" => 4,
            "ISBN13" => 5,
            "PublishedDate" => 8,
            "Description" => 9,
            "Language" => 6,
            _ => throw new ArgumentOutOfRangeException(nameof(propertyName))
        };

        Assert.That(fields[fieldIndex], Is.Empty);
    }

    [Test]
    public async Task ExportWritesEmptyMetadataStringsAsEmptyFields()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(
            authors: [],
            isbn10: string.Empty,
            isbn13: string.Empty,
            language: string.Empty,
            publishedDate: string.Empty,
            description: string.Empty));

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[3], Is.Empty);
        Assert.That(fields[4], Is.Empty);
        Assert.That(fields[5], Is.Empty);
        Assert.That(fields[6], Is.Empty);
        Assert.That(fields[8], Is.Empty);
        Assert.That(fields[9], Is.Empty);
    }

    [Test]
    public async Task ExportWritesZeroPageCount()
    {
        CatalogEntry entry = CreateEntry(metadata: CreateMetadata(pageCount: 0));

        string content = await ExportAndReadAsync([entry]);
        string[] fields = GetLines(content)[1].Split(',');

        Assert.That(fields[7], Is.EqualTo("0"));
    }

    [Test]
    public async Task ExportPreservesUnicodeCharacters()
    {
        CatalogEntry entry = CreateEntry(
            title: "Árvíztűrő tükörfúrógép – 東京",
            metadata: CreateMetadata(description: "Zażółć gęślą jaźń – Привет – こんにちは"));

        string content = await ExportAndReadAsync([entry]);

        Assert.That(content, Does.Contain("Árvíztűrő tükörfúrógép – 東京"));
        Assert.That(content, Does.Contain("Zażółć gęślą jaźń – Привет – こんにちは"));
    }

    [Test]
    public async Task ExportEscapesAllTextFieldsContainingSpecialCharacters()
    {
        CatalogEntry entry = CreateEntry(
            title: "C#, .NET",
            publisher: "Publisher, Inc.",
            metadata: CreateMetadata(
                authors: ["Doe, John"],
                isbn10: "123,456",
                isbn13: "978,123",
                language: "en,us",
                publishedDate: "2020,01",
                description: "First, second"));

        string content = await ExportAndReadAsync([entry]);
        string row = GetLines(content)[1];

        Assert.That(row, Does.Contain("\"C#, .NET\""));
        Assert.That(row, Does.Contain("\"Publisher, Inc.\""));
        Assert.That(row, Does.Contain("\"Doe, John\""));
        Assert.That(row, Does.Contain("\"123,456\""));
        Assert.That(row, Does.Contain("\"978,123\""));
        Assert.That(row, Does.Contain("\"en,us\""));
        Assert.That(row, Does.Contain("\"2020,01\""));
        Assert.That(row, Does.Contain("\"First, second\""));
    }

    [Test]
    public async Task ExportCreatesFileInSpecifiedDirectoryWithSpecifiedName()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.csv");
            CSVExporter exporter = new(path, ",");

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
            string path = Path.Combine(directory, "catalog.csv");
            await File.WriteAllTextAsync(path, "old content");

            CSVExporter exporter = new(path, ",");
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
            string path = Path.Combine(directory, "catalog.csv");
            CSVExporter exporter = new(path, ",");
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

    private static async Task<string> ExportAndReadAsync(
        IReadOnlyList<CatalogEntry> entries,
        string separator = ",")
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string path = Path.Combine(directory, "catalog.csv");
            CSVExporter exporter = new(path, separator);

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

    private static string[] GetLines(string content) =>
        content.Split(NewLine, StringSplitOptions.RemoveEmptyEntries);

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

    private static CatalogEntry CreateEntryWithTextField(string fieldName, string value)
    {
        BookMetadata metadata = CreateMetadata();

        return fieldName switch
        {
            "Title" => CreateEntry(title: value),
            "Publisher" => CreateEntry(publisher: value),
            "Authors" => CreateEntry(metadata: CreateMetadata(authors: [value])),
            "ISBN10" => CreateEntry(metadata: metadata with { ISBN10 = value }),
            "ISBN13" => CreateEntry(metadata: metadata with { ISBN13 = value }),
            "Language" => CreateEntry(metadata: metadata with { Language = value }),
            "PublishedDate" => CreateEntry(metadata: metadata with { PublishedDate = value }),
            "Description" => CreateEntry(metadata: metadata with { Description = value }),
            _ => throw new ArgumentOutOfRangeException(nameof(fieldName))
        };
    }
}
