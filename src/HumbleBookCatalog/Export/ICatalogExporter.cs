using HumbleBookCatalog.Models;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Export;

/// <summary>
/// Exports the collected information from the Humble Book Catalog.
/// </summary>
internal interface ICatalogExporter
{
    /// <summary>
    /// Exports the provided catalog entries to the configured destination.
    /// </summary>
    /// <param name="catalogEntries">
    /// The catalog entries to export.
    /// </param>
    /// <param name="cancellationToken"/>
    /// <returns>
    /// A task representing the asynchronous export operation.
    /// </returns>
    Task Export(IReadOnlyList<CatalogEntry> catalogEntries, CancellationToken cancellationToken);
}