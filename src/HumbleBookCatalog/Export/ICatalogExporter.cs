using HumbleBookCatalog.Models;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Export;

internal interface ICatalogExporter
{
    Task Export(IReadOnlyList<CatalogEntry> catalogEntries, CancellationToken cancellationToken);
}
