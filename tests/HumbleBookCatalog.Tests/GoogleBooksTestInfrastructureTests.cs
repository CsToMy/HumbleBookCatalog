using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using HumbleBookCatalog.Models;
using HumbleBookCatalog.Tests.Mocks;
using HumbleBookCatalog.Tests.TestUtils;
using NUnit.Framework;

namespace HumbleBookCatalog.Tests;

[TestFixture]
internal sealed class GoogleBooksTestInfrastructureTests
{
    [Test]
    public void TestContextCreatesProviderWithFakeTime()
    {
        using var context = new GoogleBooksApiTestContext();
        var before = context.TimeProvider.GetUtcNow();

        context.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        Assert.That(context.Provider, Is.Not.Null);
        Assert.That(context.TimeProvider.GetUtcNow(), Is.EqualTo(before.AddSeconds(5)));
    }

    [Test]
    public void JsonResponseFactoryPreservesStatusBodyAndRetryAfter()
    {
        using var response = GoogleBooksResponseFactory.CreateJsonResponse(
            HttpStatusCode.TooManyRequests,
            "{\"error\":\"rate limit\"}",
            "3");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(response.Content.ReadAsStringAsync().GetAwaiter().GetResult(),
            Is.EqualTo("{\"error\":\"rate limit\"}"));
        Assert.That(response.Headers.RetryAfter?.Delta, Is.EqualTo(TimeSpan.FromSeconds(3)));
    }

    [Test]
    public void NoContentResponseFactoryCreates204()
    {
        using var response = GoogleBooksResponseFactory.CreateNoContentResponse();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(response.Content, Is.Not.Null);
        Assert.That(response.Content.Headers.ContentLength, Is.EqualTo(0));
    }

    [Test]
    public void BatchResponseFactorySetsMultipartBoundary()
    {
        using var response = GoogleBooksResponseFactory.CreateBatchResponse("batch-body");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("multipart/mixed"));
        var boundary = response.Content.Headers.ContentType?.Parameters
            .Single(parameter => parameter.Name == "boundary")
            .Value?.Trim('"');

        Assert.That(boundary, Is.EqualTo("HUMBLE_BOOK"));
    }

    [Test]
    public void SingleBookFixtureContainsExpectedVolume()
    {
        using var document = JsonDocument.Parse(GoogleBooksTestData.SingleBookJson);

        Assert.That(document.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        Assert.That(
            document.RootElement.GetProperty("items")[0]
                .GetProperty("volumeInfo").GetProperty("title").GetString(),
            Is.EqualTo("Test Driven Development"));
    }

    [Test]
    public void RequestAssertionsAcceptExpectedGoogleBooksQuery()
    {
        var book = new Book
        {
            BookId = Guid.NewGuid(),
            Title = "Test Driven Development",
            Publisher = "Addison-Wesley"
        };

        var uri = new Uri(
            "https://books.googleapis.com/books/v1/volumes" +
            "?q=intitle%3ATest%20Driven%20Development%20inpublisher%3AAddison-Wesley" +
            "&maxResults=1&printType=books&key=test-api-key");

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);

        Assert.DoesNotThrow(() =>
            GoogleBooksRequestAssertions.AssertGetRequest(
                request,
                book,
                GoogleBooksApiTestContext.ApiKey));
    }
}
