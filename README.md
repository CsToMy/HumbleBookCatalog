# HumbleBookCatalog

HumbleBookCatalog is a C#/.NET project for building a structured catalog of e-books purchased through Humble Bundle.

The project is being developed as a console application. Its intended workflow is to parse book information from saved Humble Bundle library HTML, enrich the extracted records with bibliographic metadata, and export the catalog.

> **Project status:** Work in progress. The repository currently contains the initial application structure and core components; the complete end-to-end workflow and console interface are not implemented yet.

## Current implementation

The repository currently includes:

- HTML parsing with [AngleSharp](https://anglesharp.github.io/).
- Domain models for books, metadata, and catalog entries.
- Metadata provider implementations for Google Books and Open Library.
- CSV and JSON exporter classes and a shared exporter interface.
- NUnit test project with tests for HTML parsing.

The current `Program.cs` is still a minimal entry point. The components above should not be interpreted as a completed, user-ready workflow.

## Technology

- C#
- .NET 9
- AngleSharp
- `HttpClient`
- `System.Text.Json`
- NUnit

## Repository structure

```text
HumbleBookCatalog/
├── src/
│   └── HumbleBookCatalog/
│       ├── Export/
│       ├── Import/
│       ├── Metadata/
│       ├── Models/
│       ├── Services/
│       └── Program.cs
├── tests/
│   └── HumbleBookCatalog.Tests/
├── docs/
│   └── MVP-Specification.md
├── HumbleBookCatalog.sln
└── README.md
```

## Build and test

Build the solution:

```bash
dotnet build
```

Run the tests:

```bash
dotnet test
```

## Documentation

The detailed product and technical requirements for the planned Minimum Viable Product are maintained separately:

- [MVP Specification](docs/MVP-Specification.md)

The specification describes the intended MVP. It is not a claim that every specified feature has already been implemented.

## Development

The project is under active development. Implementation details and supported behavior may change as the MVP takes shape.
