using HumbleBookCatalog.Metadata;
using RichardSzalay.MockHttp;
using System;
using System.Net.Http;

namespace HumbleBookCatalog.Tests.Mocks;

internal sealed class OpenLibraryApiTestContext : IDisposable
{
    public MockHttpMessageHandler HttpMock { get; } = new();

    public HttpClient HttpClient { get; }

    public TrackingTimeProvider TimeProvider { get; }

    public OpenLibraryProvider Provider { get; }

    public OpenLibraryApiTestContext(DateTimeOffset? startTime = null)
    {
        TimeProvider = new TrackingTimeProvider(
            startTime ?? new DateTimeOffset(
                2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        HttpClient = HttpMock.ToHttpClient();

        Provider = new OpenLibraryProvider(
            HttpClient,
            TimeProvider);
    }

    public void Dispose() => HttpClient.Dispose();
}