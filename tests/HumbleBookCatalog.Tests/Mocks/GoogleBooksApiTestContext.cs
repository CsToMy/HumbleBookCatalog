using System;
using System.Net.Http;
using HumbleBookCatalog.Metadata;
using RichardSzalay.MockHttp;

namespace HumbleBookCatalog.Tests.Mocks;

/// <summary>
/// Provides the shared HTTP mock, test clock, and Google Books provider for provider tests.
/// </summary>
internal sealed class GoogleBooksApiTestContext : IDisposable
{
    public const string ApiKey = "test-api-key";

    public MockHttpMessageHandler HttpMock { get; } = new();
    public HttpClient HttpClient { get; }
    public TrackingTimeProvider TimeProvider { get; }
    public GoogleBookApiProvider Provider { get; }

    public GoogleBooksApiTestContext(DateTimeOffset? startTime = null)
    {
        TimeProvider = new TrackingTimeProvider(
            startTime ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        HttpClient = HttpMock.ToHttpClient();
        HttpClient.BaseAddress = new Uri("https://books.googleapis.com");
        Provider = new GoogleBookApiProvider(HttpClient, ApiKey, TimeProvider);
    }

    public void Dispose()
    {
        HttpClient.Dispose();
    }
}
