using HumbleBookCatalog.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HumbleBookCatalog.Export;

internal sealed class JSONExporter : ICatalogExporter
{
    private readonly string _path;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public JSONExporter(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = path;
    }

    public async Task Export(IReadOnlyList<CatalogEntry> catalogEntries, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string content = JsonSerializer.Serialize(
            new { Catalog = catalogEntries },
            SerializerOptions);

        await File.WriteAllTextAsync(_path, content, cancellationToken);
    }
}
