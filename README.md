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
