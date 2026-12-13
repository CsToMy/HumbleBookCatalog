using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using HumbleBookCatalog.Tests.TestUtils;
using RichardSzalay.MockHttp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class GoogleBooksBatchRequestTests
{
    private const string Boundary = "HUMBLE_BOOK";

    private static Book CreateBook(string title) => new()
    {
        BookId = Guid.NewGuid(),
        Title = title,
        Publisher = "Addison-Wesley"
    };

    private static string CreateBatchPart(
        Book book,
        HttpStatusCode statusCode,
        string? body = null,
        string? retryAfter = null)
    {
        var reasonPhrase = statusCode switch
        {
            HttpStatusCode.OK => "OK",
            HttpStatusCode.InternalServerError => "Internal Server Error",
            HttpStatusCode.TooManyRequests => "Too Many Requests",
            _ => statusCode.ToString()
        };

        return
            $"--{Boundary}\r\n" +
            "Content-Type: application/http\r\n" +
            $"Content-ID: <HumbleBook_{book.BookId:N}>\r\n\r\n" +
            $"HTTP/1.1 {(int)statusCode} {reasonPhrase}\r\n" +
            "Content-Type: application/json; charset=UTF-8\r\n" +
            (retryAfter is null ? string.Empty : $"Retry-After: {retryAfter}\r\n") +
            "\r\n" +
            (body ?? string.Empty) + "\r\n";
    }

    private static string CreateBatchBody(params string[] parts)
    {
        return string.Concat(parts) + $"--{Boundary}--\r\n";
    }

    private static void ExpectBatchResponse(GoogleBooksApiTestContext context, string body)
    {
        context.HttpMock
            .Expect(HttpMethod.Post, "*/batch")
            .Respond(_ => GoogleBooksResponseFactory.CreateBatchResponse(body, Boundary));
    }

    private static void ExpectBatchHttpError(
        GoogleBooksApiTestContext context,
        HttpStatusCode statusCode,
        string? retryAfter = null)
    {
        context.HttpMock
            .Expect(HttpMethod.Post, "*/batch")
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(statusCode);

                if (retryAfter is not null)
                {
                    response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
                }

                return response;
            });
    }

    private static void ExpectBatchHttpException(GoogleBooksApiTestContext context)
    {
        context.HttpMock
            .Expect(HttpMethod.Post, "*/batch")
            .Respond(_ => throw new HttpRequestException("Simulated network failure."));
    }

    private static async Task<IReadOnlyList<BookMetadata>> CompleteWithFakeTimeAsync(
        GoogleBooksApiTestContext context,
        Task<IReadOnlyList<BookMetadata>> operation)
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
                // Batch retries also use exponential backoff; advance beyond every configured delay.
                context.TimeProvider.Advance(TimeSpan.FromMinutes(1));
            }
        }

        return await operation;
    }

    private static void ExpectBatchTimeout(GoogleBooksApiTestContext context)
    {
        context.HttpMock
            .Expect(HttpMethod.Post, "*/batch")
            .Respond(_ => throw new TaskCanceledException(
                "Simulated HTTP request timeout."));
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncReturnsMetadataForAllSuccessfulParts()
    {
        using var context = new GoogleBooksApiTestContext();
        var firstBook = CreateBook("First book");
        var secondBook = CreateBook("Second book");

        var responseBody = CreateBatchBody(
            CreateBatchPart(firstBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson),
            CreateBatchPart(secondBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson));

        ExpectBatchResponse(context, responseBody);

        var result = await context.Provider.GetBooksMetadataInBatchAsync(
            new[] { firstBook, secondBook },
            default);

        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result.Select(metadata => metadata.BookId),
            Is.EquivalentTo(new[] { firstBook.BookId, secondBook.BookId }));
        Assert.That(result.All(metadata => metadata.Title == "Test Driven Development"), Is.True);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesTooManyRequestsParts()
    {
        using var context = new GoogleBooksApiTestContext();
        var successfulBook = CreateBook("Successful book");
        var retryBook = CreateBook("Rate limited book");

        var firstResponse = CreateBatchBody(
            CreateBatchPart(successfulBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson),
            CreateBatchPart(retryBook, HttpStatusCode.TooManyRequests));

        var retryResponse = CreateBatchBody(
            CreateBatchPart(retryBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson));

        ExpectBatchResponse(context, firstResponse);
        ExpectBatchResponse(context, retryResponse);

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { successfulBook, retryBook },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result.Select(metadata => metadata.BookId),
            Is.EquivalentTo(new[] { successfulBook.BookId, retryBook.BookId }));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncHonorsRetryAfterWhenItExceedsBackoff()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Rate limited book");

        var firstResponse = CreateBatchBody(
            CreateBatchPart(book, HttpStatusCode.TooManyRequests, retryAfter: "5"));
        var retryResponse = CreateBatchBody(
            CreateBatchPart(book, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson));

        ExpectBatchResponse(context, firstResponse);
        ExpectBatchResponse(context, retryResponse);

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        // Wait until the Retry-After timer is registered before advancing the fake clock.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(3));

        Assert.That(operation.IsCompleted, Is.False);

        context.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        var result = await operation;

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncStopsAfterMaximumRetryAttempts()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Unavailable book");

        var failedResponse = CreateBatchBody(
            CreateBatchPart(book, HttpStatusCode.InternalServerError));

        // One initial request plus three retries.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            ExpectBatchResponse(context, failedResponse);
        }

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Is.Empty);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesOuterServiceUnavailableResponse()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Temporarily unavailable book");

        ExpectBatchHttpError(context, HttpStatusCode.ServiceUnavailable);
        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(book, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesTimeout()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Temporarily unavailable book");

        ExpectBatchTimeout(context);
        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(book, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesHttpRequestException()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Temporarily unavailable book");

        ExpectBatchHttpException(context);
        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(book, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncHonorsOuterRetryAfterWhenItExceedsBackoff()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Temporarily unavailable book");

        ExpectBatchHttpError(
            context,
            HttpStatusCode.ServiceUnavailable,
            retryAfter: "5");
        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(book, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        // Wait until the Retry-After timer is registered before advancing the fake clock.
        await context.TimeProvider.WaitForTimerAsync();
        context.TimeProvider.Advance(TimeSpan.FromSeconds(3));

        Assert.That(operation.IsCompleted, Is.False);

        context.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        var result = await operation;

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].BookId, Is.EqualTo(book.BookId));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesOnlyFailedParts()
    {
        using var context = new GoogleBooksApiTestContext();
        var successfulBook = CreateBook("Successful book");
        var retryBook = CreateBook("Retry book");

        var firstResponse = CreateBatchBody(
            CreateBatchPart(successfulBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson),
            CreateBatchPart(retryBook, HttpStatusCode.InternalServerError));

        var retryResponse = CreateBatchBody(
            CreateBatchPart(retryBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson));

        ExpectBatchResponse(context, firstResponse);
        ExpectBatchResponse(context, retryResponse);

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { successfulBook, retryBook },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result.Select(metadata => metadata.BookId),
            Is.EquivalentTo(new[] { successfulBook.BookId, retryBook.BookId }));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

    [Test]
    public void GetBooksMetadataInBatchAsyncDoesNotRetryNonRetryableOuterHttpError()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Invalid request book");

        ExpectBatchHttpError(context, HttpStatusCode.BadRequest);

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        Assert.ThrowsAsync<HttpRequestException>(async () => await operation);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBooksMetadataInBatchAsyncDoesNotRetryNonRetryablePartError()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Invalid request book");

        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(book, HttpStatusCode.BadRequest)));

        var result = await context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        Assert.That(result, Is.Empty);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public async Task GetBooksMetadataInBatchAsyncRetriesBooksMissingFromBatchResponse()
    {
        using var context = new GoogleBooksApiTestContext();
        var returnedBook = CreateBook("Returned book");
        var missingBook = CreateBook("Missing book");

        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(returnedBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(missingBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { returnedBook, missingBook },
            default);

        var result = await CompleteWithFakeTimeAsync(context, operation);

        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result.Select(metadata => metadata.BookId),
            Is.EquivalentTo(new[] { returnedBook.BookId, missingBook.BookId }));
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public void GetBooksMetadataInBatchAsyncThrowsForUnexpectedBookId()
    {
        using var context = new GoogleBooksApiTestContext();
        var requestedBook = CreateBook("Requested book");
        var unexpectedBook = CreateBook("Unexpected book");

        ExpectBatchResponse(
            context,
            CreateBatchBody(
                CreateBatchPart(unexpectedBook, HttpStatusCode.OK, GoogleBooksTestData.SingleBookJson)));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { requestedBook },
            default);

        Assert.ThrowsAsync<InvalidDataException>(async () => await operation);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }


    [Test]
    public void GetBooksMetadataInBatchAsyncThrowsForDuplicateBookId()
    {
        using var context = new GoogleBooksApiTestContext();
        var book = CreateBook("Duplicate book");

        var duplicatePart = CreateBatchPart(
            book,
            HttpStatusCode.OK,
            GoogleBooksTestData.SingleBookJson);

        ExpectBatchResponse(
            context,
            CreateBatchBody(duplicatePart, duplicatePart));

        var operation = context.Provider.GetBooksMetadataInBatchAsync(
            new[] { book },
            default);

        Assert.ThrowsAsync<InvalidDataException>(async () => await operation);
        context.HttpMock.VerifyNoOutstandingExpectation();
    }

}
