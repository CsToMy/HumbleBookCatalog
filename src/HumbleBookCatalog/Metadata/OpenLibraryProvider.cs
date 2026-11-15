using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Metadata;

internal sealed class OpenLibraryProvider(HttpClient client) : IBookMetaDataProvider
{
    private readonly HttpClient _client = client;

    public async Task<BookMetadata> GetBookMetadataAsync(Book book, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }

    public async Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
