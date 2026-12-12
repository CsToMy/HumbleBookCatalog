using HumbleBookCatalog.Models;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Metadata;

/// <summary>
/// Interface for fetching meta data about the books from various APIs.
/// </summary>
internal interface IBookMetaDataProvider
{
    /// <summary>
    /// Fetches meta data for one book.
    /// </summary>
    /// <param name="book">Requested book</param>
    /// <param name="cancellationToken"/>
    /// <returns><see cref="BookMetadata"/> containing information regarding the given book.</returns>
    Task<BookMetadata?> GetBookMetadataAsync(Book book, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches information for multiple books.
    /// </summary>
    /// <param name="books">List of <see cref="Book"/> instances that requires meta data.</param>
    /// <param name="cancellationToken"/>
    /// <returns>List of <see cref="BookMetadata"/> containing information regarding the given books.</returns>
    Task<IReadOnlyList<BookMetadata>> GetBooksMetadataInBatchAsync(IReadOnlyList<Book> books, CancellationToken cancellationToken);
}
