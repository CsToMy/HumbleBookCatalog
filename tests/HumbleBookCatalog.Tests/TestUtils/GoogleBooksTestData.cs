using System;
using System.IO;

namespace HumbleBookCatalog.Tests.TestUtils;

/// <summary>
/// Loads shared JSON fixtures used by Google Books provider tests.
/// </summary>
internal static class GoogleBooksTestData
{
    public static string SingleBookJson =>
        File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "TestData",
            "GoogleBooks",
            "single-book.json"));
}
