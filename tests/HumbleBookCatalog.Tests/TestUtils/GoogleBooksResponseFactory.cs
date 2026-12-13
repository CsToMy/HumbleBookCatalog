using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace HumbleBookCatalog.Tests.TestUtils;

/// <summary>
/// Creates HTTP responses used by Google Books provider tests.
/// </summary>
internal static class GoogleBooksResponseFactory
{
    public static HttpResponseMessage CreateJsonResponse(
        HttpStatusCode statusCode,
        string json,
        string? retryAfter = null)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json)
        };

        if (!string.IsNullOrWhiteSpace(retryAfter))
        {
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        }

        return response;
    }

    public static HttpResponseMessage CreateNoContentResponse()
    {
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    public static HttpResponseMessage CreateBatchResponse(
        string body,
        string boundary = "HUMBLE_BOOK")
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body)
        };

        response.Content.Headers.ContentType =
            new MediaTypeHeaderValue("multipart/mixed");
        response.Content.Headers.ContentType.Parameters.Add(
            new NameValueHeaderValue("boundary", $"\"{boundary}\""));

        return response;
    }
}
