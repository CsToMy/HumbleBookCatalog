using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Export;

internal sealed class CSVExporter : ICatalogExporter
{
    public async Task Export(IReadOnlyList<CatalogEntry> catalogEntries, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
