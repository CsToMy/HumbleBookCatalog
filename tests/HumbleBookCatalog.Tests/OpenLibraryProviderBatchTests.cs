using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using RichardSzalay.MockHttp;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class OpenLibraryProviderBatchTests
{
    [Test]
    public async Task GetBooksMetadataInBatchAsyncReturnsMetadataForMatchedEditions()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "title": "Test Book",
                    "author_name": ["Search Author"],
                    "editions": {
                        "docs": [
                            {
                                "key": "/books/OL123M",
                                "publisher": ["Test Publisher"]
                            }
                        ]
                    }
                }
            ]
        }
        """;

        const string booksApiJson = """
        {
            "OLID:OL123M": {
                "title": "Test Book",
                "authors": [{ "name": "Edition Author" }],
                "number_of_pages": 123,
                "publish_date": "2023",
                "identifiers": {
                    "isbn_10": ["1234567890"],
                    "isbn_13": ["9781234567890"]
                },
                "languages": [{ "key": "/languages/eng" }]
            }
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/api/books.json*")
            .Respond("application/json", booksApiJson);

        var bookId = Guid.NewGuid();
        IReadOnlyList<BookMetadata> result = await context.Provider.GetBooksMetadataInBatchAsync(
            new[]
            {
                new Book
                {
                    BookId = bookId,
                    Title = "Test Book",
                    Publisher = "Test Publisher"
                }
            },
            default);

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(bookId));
        Assert.That(result[0].Title, Is.EqualTo("Test Book"));
        Assert.That(result[0].Authors, Is.EqualTo(new[] { "Edition Author" }));
        Assert.That(result[0].ISBN10, Is.EqualTo("1234567890"));
        Assert.That(result[0].ISBN13, Is.EqualTo("9781234567890"));
        Assert.That(result[0].PublishedDate, Is.EqualTo("2023"));
        Assert.That(result[0].PageCount, Is.EqualTo(123));
        Assert.That(result[0].Language, Is.EqualTo("eng"));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncReturnsEmptyWhenSearchHasNoMatches()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{ "docs": [] }""");

        var result = await context.Provider.GetBooksMetadataInBatchAsync(
            new[]
            {
                new Book
                {
                    BookId = Guid.NewGuid(),
                    Title = "Unknown Book",
                    Publisher = "Unknown Publisher"
                }
            },
            default);

        Assert.That(result, Is.Empty);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }
}
