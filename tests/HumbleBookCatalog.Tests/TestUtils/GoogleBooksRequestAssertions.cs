using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using HumbleBookCatalog.Models;
using NUnit.Framework;

namespace HumbleBookCatalog.Tests.TestUtils;

/// <summary>
/// Contains assertions for the outgoing Google Books single-book request.
/// </summary>
internal static class GoogleBooksRequestAssertions
{
    public static void AssertGetRequest(
        HttpRequestMessage request,
        Book expectedBook,
        string expectedApiKey)
    {
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(request.RequestUri, Is.Not.Null);

        var uri = request.RequestUri!;
        Assert.That(uri.Scheme, Is.EqualTo(Uri.UriSchemeHttps));
        Assert.That(uri.Host, Is.EqualTo("books.googleapis.com"));
        Assert.That(uri.AbsolutePath, Is.EqualTo("/books/v1/volumes"));

        var query = ParseQuery(uri.Query);
        var expectedSearch = $"intitle:{expectedBook.Title}";

        if (!string.IsNullOrWhiteSpace(expectedBook.Publisher))
        {
            expectedSearch += $" inpublisher:{expectedBook.Publisher}";
        }

        Assert.That(query["q"], Is.EqualTo(expectedSearch));
        Assert.That(query["maxResults"], Is.EqualTo("1"));
        Assert.That(query["printType"], Is.EqualTo("books"));
        Assert.That(query["key"], Is.EqualTo(expectedApiKey));
    }

    private static Dictionary<string, string> ParseQuery(string queryString)
    {
        return queryString
            .TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0].Replace('+', ' ')),
                pair => Uri.UnescapeDataString(
                    pair.Length > 1 ? pair[1].Replace('+', ' ') : string.Empty),
                StringComparer.Ordinal);
    }
}
