using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using HumbleBookCatalog.Metadata;
using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using HumbleBookCatalog.Tests.TestUtils;
using NUnit.Framework;
using RichardSzalay.MockHttp;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class GoogleBooksSingleRequestTests
{
    private static Book CreateBook() => new()
    {
        BookId = Guid.NewGuid(),
        Title = "Test Driven Development",
        Publisher = "Addison-Wesley"
    };

    private static void ExpectResponse(
        GoogleBooksApiTestContext context,
        HttpStatusCode statusCode,
        string? body = null,
        string? retryAfter = null)
    {
        context.HttpMock
            .Expect(HttpMethod.Get, "https://books.googleapis.com/books/v1/volumes*")
            .Respond(_ => GoogleBooksResponseFactory.CreateJsonResponse(
                statusCode,
                body ?? string.Empty,
                retryAfter));
    }

    private static async Task CompleteWithFakeTimeAsync(
        GoogleBooksApiTestContext context,
        Task<BookMetadata?> operation)
    {
        while (!operation.IsCompleted)
        {
            var timerTask = context.TimeProvider.WaitForTimerAsync().AsTask();
            var completedTask = await Task.WhenAny(operation, timerTask);

            if (completedTask == operation)
            {
                break;
            }

            await timerTask;

            if (!operation.IsCompleted)
            {
                // A later retry can use a longer exponential backoff (2, 4, ... seconds).
                // Advancing by a minute guarantees that the registered delay has elapsed.
                context.TimeProvider.Advance(TimeSpan.FromMinutes(1));
            }
        }

        await operation;
    }

    [Test]
    public async Task GetBookMetadataAsyncReturnsMetadataFor200()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        ExpectResponse(context, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson);

        var result = await context.Provider.GetBookMetadataAsync(book);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.BookId, Is.EqualTo(book.BookId));
        Assert.That(result.Title, Is.EqualTo("Test Driven Development"));
    }

    [Test]
    public async Task GetBookMetadataAsyncReturnsNullFor204()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        context.HttpMock
            .When(HttpMethod.Get, "https://books.googleapis.com/books/v1/volumes*")
            .Respond(_ => GoogleBooksResponseFactory.CreateNoContentResponse());

        var result = await context.Provider.GetBookMetadataAsync(book);

        Assert.That(result, Is.Null);
    }

    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.Unauthorized)]
    public void GetBookMetadataAsyncDoesNotRetryForNonRetryableStatusCodes(HttpStatusCode statusCode)
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        ExpectResponse(context, statusCode);

        Assert.ThrowsAsync<HttpRequestException>(
            async () => await context.Provider.GetBookMetadataAsync(book));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task GetBookMetadataAsyncRetriesAndSucceedsOnSecondAttempt(HttpStatusCode statusCode)
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        ExpectResponse(context, statusCode);
        ExpectResponse(context, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson);

        var operation = context.Provider.GetBookMetadataAsync(book);
        await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(operation.Result, Is.Not.Null);
        Assert.That(operation.Result!.BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBookMetadataAsyncSucceedsOnFourthAttempt()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        ExpectResponse(context, HttpStatusCode.InternalServerError);
        ExpectResponse(context, HttpStatusCode.InternalServerError);
        ExpectResponse(context, HttpStatusCode.InternalServerError);
        ExpectResponse(context, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson);

        var operation = context.Provider.GetBookMetadataAsync(book);
        await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(operation.Result, Is.Not.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBookMetadataAsyncThrowsAfterFourFailedAttempts()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        for (var i = 0; i <= GoogleBookApiProvider.MAX_RETRIES; i++)
        {
            ExpectResponse(context, HttpStatusCode.InternalServerError);
        }

        var operation = context.Provider.GetBookMetadataAsync(book);
        Assert.ThrowsAsync<HttpRequestException>(async () =>
            await CompleteWithFakeTimeAsync(context, operation));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBookMetadataAsyncHonorsRetryAfterWhenItExceedsBackoff()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook();
        ExpectResponse(context, HttpStatusCode.TooManyRequests, retryAfter: "5");
        ExpectResponse(context, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson);

        var operation = context.Provider.GetBookMetadataAsync(book);

        // Wait until the Retry-After timer is registered before advancing the fake clock.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(3));

        Assert.That(operation.IsCompleted, Is.False);

        context.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        await operation;

        Assert.That(operation.Result, Is.Not.Null);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }
}
