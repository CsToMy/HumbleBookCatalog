
using HumbleBookCatalog.Metadata;
using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using RichardSzalay.MockHttp;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class OpenLibraryProviderRetryTests
{
    private static Book CreateBook(string? title = null) => new()
    {
        BookId = Guid.NewGuid(),
        Title = title ?? "Test Driven Development",
        Publisher = "Addison-Wesley"
    };

    [Test]
    public async Task GetBookMetadataAsyncRetriesSearchRequestAfter503()
    {
        var httpMock = new MockHttpMessageHandler();

        using var httpClient = httpMock.ToHttpClient();

        var timeProvider = new TrackingTimeProvider(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var provider = new OpenLibraryProvider(
            httpClient,
            timeProvider);

        httpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ => new HttpResponseMessage(
                HttpStatusCode.ServiceUnavailable));

        httpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var operation = provider.GetBookMetadataAsync(CreateBook());

        // Wait until the retry delay has registered its timer.
        await timeProvider.WaitForTimerAsync();

        // Simulate the passage of the initial 5-second delay.
        timeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Null);

        httpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncRetriesTwiceAndSucceedsOnThirdAttempt()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(HttpStatusCode.ServiceUnavailable);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(HttpStatusCode.ServiceUnavailable);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var startTime = context.TimeProvider.GetUtcNow();

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        // First retry: 5 seconds.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        // Second retry: 10 seconds.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(10));

        var result = await operation;

        Assert.That(result, Is.Null);

        Assert.That(
            context.TimeProvider.GetUtcNow(),
            Is.EqualTo(startTime.AddSeconds(15)));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncDoesNotRetryAfterMaxRetriesReached()
    {
        using var context = new OpenLibraryApiTestContext();

        for (var i = 0; i < 3; i++)
        {
            context.HttpMock
                .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
                .Respond(HttpStatusCode.ServiceUnavailable);
        }

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        // First retry: 5 seconds.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        // Second retry: 10 seconds.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(10));

        Assert.ThrowsAsync<HttpRequestException>(
            async () => await operation);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    public async Task GetBookMetadataAsyncDoesNotRetryForNonRetryableStatusCodes(HttpStatusCode statusCode)
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(statusCode);

        Assert.ThrowsAsync<HttpRequestException>(
            async () => await context.Provider.GetBookMetadataAsync(CreateBook()));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullForNoContentWithoutRetry()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(HttpStatusCode.NoContent);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncUsesRetryAfterWhenItExceedsExponentialBackoff()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(
                    HttpStatusCode.ServiceUnavailable);

                response.Headers.RetryAfter =
                    new System.Net.Http.Headers.RetryConditionHeaderValue(
                        TimeSpan.FromSeconds(20));

                return response;
            });

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var startTime = context.TimeProvider.GetUtcNow();

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();

        context.TimeProvider.Advance(TimeSpan.FromSeconds(20));

        var result = await operation;

        Assert.That(result, Is.Null);

        Assert.That(
            context.TimeProvider.GetUtcNow(),
            Is.EqualTo(startTime.AddSeconds(20)));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncUsesExponentialBackoffWhenRetryAfterIsShorter()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(
                    HttpStatusCode.ServiceUnavailable);

                response.Headers.RetryAfter =
                    new System.Net.Http.Headers.RetryConditionHeaderValue(
                        TimeSpan.FromSeconds(2));

                return response;
            });

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var startTime = context.TimeProvider.GetUtcNow();

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();

        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Null);
        Assert.That(
            context.TimeProvider.GetUtcNow(),
            Is.EqualTo(startTime.AddSeconds(5)));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncRespectsRetryAfterHttpDate()
    {
        var startTime = new DateTimeOffset(
            2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        using var context = new OpenLibraryApiTestContext(startTime);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(
                    HttpStatusCode.ServiceUnavailable);

                response.Headers.RetryAfter =
                    new System.Net.Http.Headers.RetryConditionHeaderValue(
                        startTime.AddSeconds(20));

                return response;
            });

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();

        context.TimeProvider.Advance(TimeSpan.FromSeconds(20));

        var result = await operation;

        Assert.That(result, Is.Null);

        Assert.That(
            context.TimeProvider.GetUtcNow(),
            Is.EqualTo(startTime.AddSeconds(20)));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncRetriesAfterHttpRequestException()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ => throw new HttpRequestException("Network error"));

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncRetriesAfterTimeout()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(_ => throw new OperationCanceledException("Simulated timeout"));

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncDoesNotRetryAfterExplicitCancellation()
    {
        using var context = new OpenLibraryApiTestContext();
        using var cancellationTokenSource = new CancellationTokenSource();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(HttpStatusCode.ServiceUnavailable);

        var operation = context.Provider.GetBookMetadataAsync(
            CreateBook(),
            cancellationTokenSource.Token);

        // Wait until the retry delay has started.
        await context.TimeProvider.WaitForTimerAsync();

        // Explicitly cancel the operation.
        await cancellationTokenSource.CancelAsync();

        Assert.ThrowsAsync<TaskCanceledException>(
            async () => await operation);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncRetriesEditionRequestWithoutRepeatingSearch()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Test Author"],
                    "language": ["eng"],
                    "editions": {
                        "docs": [
                            {
                                "key": "/books/OL123M"
                            }
                        ]
                    }
                }
            ]
        }
        """;

        const string editionJson = """
        {
            "title": "Test Book",
            "number_of_pages": 200,
            "publish_date": "2024",
            "isbn_10": ["1234567890"],
            "isbn_13": ["9781234567890"]
        }
        """;

        // Search succeeds.
        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        // First Edition request fails.
        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/books/OL123M.json")
            .Respond(HttpStatusCode.ServiceUnavailable);

        // Edition retry succeeds.
        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/books/OL123M.json")
            .Respond("application/json", editionJson);

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Title, Is.EqualTo("Test Book"));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }



    [Test]
    public async Task GetBookMetadataAsyncRetriesSearchBeforeRequestingEdition()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Test Author"],
                    "language": ["eng"],
                    "editions": {
                        "docs": [
                            {
                                "key": "/books/OL123M"
                            }
                        ]
                    }
                }
            ]
        }
        """;

        const string editionJson = """
        {
            "title": "Test Book",
            "number_of_pages": 200,
            "publish_date": "2024",
            "isbn_10": ["1234567890"],
            "isbn_13": ["9781234567890"]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(HttpStatusCode.ServiceUnavailable);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/books/OL123M.json")
            .Respond("application/json", editionJson);

        var operation = context.Provider.GetBookMetadataAsync(CreateBook());

        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        var result = await operation;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Title, Is.EqualTo("Test Book"));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenSearchHasNoResults()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":[]}""");

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }



    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenSearchResultHasNoEditions()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Test Author"],
                    "language": ["eng"],
                    "editions": {
                        "docs": []
                    }
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncEscapesSpecialCharactersInSearchTitle()
    {
        using var context = new OpenLibraryApiTestContext();
        var book = CreateBook("C# & C++: A/B? #1");

        Uri? requestedUri = null;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond(request =>
            {
                requestedUri = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"docs":[]}""",
                        System.Text.Encoding.UTF8,
                        "application/json")
                };
            });

        var result = await context.Provider.GetBookMetadataAsync(book);

        Assert.That(result, Is.Null);
        Assert.That(requestedUri, Is.Not.Null);

        Assert.That(
            requestedUri!.Query,
            Does.Contain("title=C%23%20%26%20C%2B%2B%3A%20A%2FB%3F%20%231"));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [TestCase("/authors/OL123A")]
    [TestCase("/books/OL123W")]
    [TestCase("/books/OL123M/extra")]
    [TestCase("/books/OL123")]
    [TestCase("/books/ABC123M")]
    [TestCase("https://example.com/books/OL123M")]
    [TestCase("/books/OL123M.json")]
    public async Task GetBookMetadataAsyncRejectsMalformedEditionKeys(string editionKey)
    {
        using var context = new OpenLibraryApiTestContext();

        var searchJson = $$"""
        {
            "docs": [
                {
                    "editions": {
                        "docs": [
                            {
                                "key": "{{editionKey}}"
                            }
                        ]
                    }
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        Assert.ThrowsAsync<InvalidDataException>(
            async () => await context.Provider.GetBookMetadataAsync(CreateBook()));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncThrowsWhenEditionKeyIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "editions": {
                        "docs": [
                            {
                                "title": "Test Edition"
                            }
                        ]
                    }
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        Assert.ThrowsAsync<InvalidDataException>(
            async () => await context.Provider.GetBookMetadataAsync(CreateBook()));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncThrowsWhenEditionKeyHasInvalidType()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "editions": {
                        "docs": [
                            {
                                "key": 123
                            }
                        ]
                    }
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        Assert.ThrowsAsync<InvalidDataException>(
            async () => await context.Provider.GetBookMetadataAsync(CreateBook()));

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenSearchDocsIsNotAnArray()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": {
                "title": "Test Book"
            }
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);

        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenSearchDocsIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"numFound": 0}""");

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenFirstSearchResultIsNotObject()
    {
        using var context = new OpenLibraryApiTestContext();

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", """{"docs":["invalid"]}""");

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenEditionsIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "title": "Test Book"
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenEditionsIsNotObject()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "editions": []
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsNullWhenEditionDocsIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "editions": {
                        "numFound": 0
                    }
                }
            ]
        }
        """;

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        Assert.That(result, Is.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    private const string ValidEditionJson = """
    {
        "title": "Test Book",
        "number_of_pages": 200,
        "publish_date": "2024",
        "isbn_10": ["1234567890"],
        "isbn_13": ["9781234567890"]
    }
    """;

    private static async Task<BookMetadata?> ExecuteWithSearchJsonAsync(
        OpenLibraryApiTestContext context,
        string searchJson)
    {
        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/search.json*")
            .Respond("application/json", searchJson);

        context.HttpMock
            .Expect(HttpMethod.Get, "https://openlibrary.org/books/OL123M.json")
            .Respond("application/json", ValidEditionJson);

        var result = await context.Provider.GetBookMetadataAsync(CreateBook());

        context.HttpMock.VerifyNoOutstandingExpectation();

        return result;
    }


    [Test]
    public async Task GetBookMetadataAsyncExtractsMultipleAuthors()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Author One", "Author Two", "Author Three"],
                    "language": ["eng"],
                    "editions": {
                        "docs": [{ "key": "/books/OL123M" }]
                    }
                }
            ]
        }
        """;

        var result = await ExecuteWithSearchJsonAsync(context, searchJson);

        Assert.That(result, Is.Not.Null);
        Assert.That(
            result!.Authors,
            Is.EquivalentTo(new[] { "Author One", "Author Two", "Author Three" }));
    }


    [Test]
    public async Task GetBookMetadataAsyncExtractsAuthorsFromMultipleSearchResults()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Author One"],
                    "language": ["eng"],
                    "editions": {
                        "docs": [{ "key": "/books/OL123M" }]
                    }
                },
                {
                    "author_name": ["Author Two", "Author Three"],
                    "language": ["eng"]
                }
            ]
        }
        """;

        var result = await ExecuteWithSearchJsonAsync(context, searchJson);

        Assert.That(result, Is.Not.Null);
        Assert.That(
            result!.Authors,
            Is.EquivalentTo(new[] { "Author One", "Author Two", "Author Three" }));
    }


    [Test]
    public async Task GetBookMetadataAsyncRecognizesEnglishLanguage()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Test Author"],
                    "language": ["fre", "eng", "ger"],
                    "editions": {
                        "docs": [{ "key": "/books/OL123M" }]
                    }
                }
            ]
        }
        """;

        var result = await ExecuteWithSearchJsonAsync(context, searchJson);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Language, Is.EqualTo("eng"));
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsEmptyLanguageWhenEnglishIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "author_name": ["Test Author"],
                    "language": ["fre", "ger"],
                    "editions": {
                        "docs": [{ "key": "/books/OL123M" }]
                    }
                }
            ]
        }
        """;

        var result = await ExecuteWithSearchJsonAsync(context, searchJson);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Language, Is.Empty);
    }


    [Test]
    public async Task GetBookMetadataAsyncReturnsEmptyAuthorsWhenAuthorNameIsMissing()
    {
        using var context = new OpenLibraryApiTestContext();

        const string searchJson = """
        {
            "docs": [
                {
                    "language": ["eng"],
                    "editions": {
                        "docs": [{ "key": "/books/OL123M" }]
                    }
                }
            ]
        }
        """;

        var result = await ExecuteWithSearchJsonAsync(context, searchJson);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Authors, Is.Empty);
    }

}
