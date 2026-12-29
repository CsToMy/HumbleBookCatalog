# HumbleBookCatalog

HumbleBookCatalog is a C#/.NET project for building a structured catalog of e-books purchased through Humble Bundle.

The planned workflow is to extract book information from saved Humble Bundle library HTML, enrich the records with metadata from external bibliographic APIs, and export the catalog.

> **Project status: In progress.** The project is under active development. Its core components are being built and tested, but the complete application workflow and console interface are not yet implemented.

## Current implementation

The repository currently contains:

- HTML parsing with [AngleSharp](https://anglesharp.github.io/).
- Domain models for books and metadata.
- Metadata providers for Google Books and Open Library (still under development).
- Export components for **CSV** and **JSON**.
- An NUnit test project with automated tests for core components.

These components are not yet integrated into a complete, user-ready application.

## File validation

The file validation component checks the configured import and export directories and validates the selected file names before the corresponding workflow proceeds.

- **Directory validation:** Checks whether a directory exists and can be used for writing. It creates a temporary test file, writes a byte to it, and removes it when the stream is closed. Access-denied, missing-directory, and I/O errors are mapped to the corresponding `DirectoryProblem` values.
- **Export file validation:** Rejects empty or invalid file names and directory separators, and checks whether a file with the requested name already exists. It does not create the export file.
- **Import file validation:** Rejects empty or invalid file names and directory separators, checks whether the file exists, and accepts the `.html` extension case-insensitively.

Directory validation is performed separately from file-name validation. Import-file validation does not test whether the file can actually be opened for reading; the file operation must still handle access and I/O errors when it is performed.

## Technology

- C#
- .NET 9
- AngleSharp
- HttpClient
- System.Text.Json
- NUnit
- RichardSzalay.MockHttp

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

## Export

The project currently contains CSV and JSON exporter components. They are responsible for serializing collected catalog entries into their respective formats. Application-level orchestration and configuration are not yet integrated.

### CSV export

The CSV exporter writes one record per catalog entry. The output contains the following columns, in this order:

| Column | Source |
|---|---|
| `BookId` | `Book.BookId` |
| `Title` | `Book.Title` |
| `Publisher` | `Book.Publisher` |
| `Authors` | `BookMetadata.Authors` |
| `ISBN10` | `BookMetadata.ISBN10` |
| `ISBN13` | `BookMetadata.ISBN13` |
| `Language` | `BookMetadata.Language` |
| `PageCount` | `BookMetadata.PageCount` |
| `PublishedDate` | `BookMetadata.PublishedDate` |
| `Description` | `BookMetadata.Description` |

CSV behavior:

- The column separator is configurable. If the supplied separator is null, empty, or whitespace, the exporter uses a semicolon (`;`).
- Multiple authors are joined with `; `, independently of the CSV column separator.
- Fields containing the configured column separator, a double quote, or a line break are enclosed in double quotes.
- Double quotes inside a quoted field are escaped by doubling them.
- Null and empty string values are written as empty fields.
- Page counts are formatted using invariant culture.
- The exporter writes to the supplied file path. The destination directory must already exist. An existing file at that path is overwritten.
- Export supports cancellation through a `CancellationToken`.

The CSV exporter currently builds the content in memory before writing it. Streaming output is not implemented.

### JSON export

The JSON exporter writes the catalog as a JSON object with a `catalog` array. Each array item contains the original `book` data and its optional `metadata` object.

Example structure:

```json
{
  "catalog": [
    {
      "book": {
        "bookId": "00000000-0000-0000-0000-000000000000",
        "title": "Clean Code",
        "publisher": "Prentice Hall"
      },
      "metadata": {
        "authors": [
          "Robert C. Martin"
        ],
        "isbn10": "0132350882",
        "isbn13": "9780132350884",
        "publishedDate": "2008",
        "description": "A description of the book.",
        "pageCount": 464,
        "title": "Clean Code",
        "language": "en",
        "bookId": "00000000-0000-0000-0000-000000000000"
      }
    }
  ]
}
```

JSON behavior:

- The root object contains a `catalog` array, including when the catalog is empty.
- Each entry preserves the `CatalogEntry` structure with separate `book` and `metadata` properties.
- Property names use camel case.
- Authors are represented as a JSON array.
- ISBN identifiers are serialized as strings.
- Unavailable optional values are represented as JSON `null`; properties are not omitted.
- The output is indented for readability and written as UTF-8.
- The exporter writes to the supplied file path. The destination directory must already exist. An existing file at that path is overwritten.
- Export supports cancellation through a `CancellationToken`.

The JSON exporter serializes the catalog in memory before writing the file. Streaming output is not implemented.

## Build and test

Build the solution:

```bash
dotnet build
```

Run the automated tests:

```bash
dotnet test
```

## Continuous integration

The repository uses **GitHub Actions** to automatically clean, restore, build, and test the solution with the **Release** configuration on **.NET 9**.

The CI workflow (`.github/workflows/ci.yml`) runs:

- On every push to any branch.
- When a pull request targeting `master` is opened or updated (and for other pull request synchronization events).
- When manually started using the **Run workflow** option in the GitHub Actions tab (`workflow_dispatch`).

The workflow performs these steps:

1. Checks out the repository.
2. Sets up the .NET 9 SDK.
3. Cleans the solution.
4. Restores NuGet dependencies.
5. Builds the solution in Release configuration using MSBuild graph build and parallel execution (`-graph -m`).
6. Runs the automated tests without rebuilding or restoring.

This is currently a **CI (Continuous Integration)** workflow. It validates changes automatically; it does not publish or deploy the application, so continuous delivery/deployment (CD) is not configured yet.

## Roadmap

The following items are planned as development progresses:

- Complete and improve the metadata providers.
- Add application configuration, including configurable API settings and provider options.
- Integrate importing, metadata enrichment, and exporting into a complete application workflow.
- Implement the console user interface.
- Complete and integrate CSV and JSON catalog export.
- Improve documentation and test coverage.

## Documentation

The [MVP Specification](docs/MVP-Specification.md) describes the planned product scope, requirements, and acceptance criteria. It represents the intended MVP and does not imply that all listed features are already implemented.

---

The project is under active development. Features, implementation details, and supported behavior may change as development continues.
