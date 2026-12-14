
using HumbleBookCatalog.Metadata;
using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using RichardSzalay.MockHttp;
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class OpenLibraryProviderRetryTests
{
    private static Book CreateBook() => new()
    {
        BookId = Guid.NewGuid(),
        Title = "Test Driven Development",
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
}
