# Contributing

Bug reports, ideas, and pull requests are welcome. Please open an [issue](https://github.com/meelinaa/Elementum/issues) first if you plan a larger change. Report security problems as described in the [security policy](SECURITY.md).

## Setup

You need the .NET 11 SDK (or newer) and Docker. The [README](README.md#getting-started) describes how to start everything. Get the tools of this repository (Stryker, ReportGenerator, EF Core) with:

```bash
dotnet tool restore
```

## Guidelines

- **Architecture:** Dependencies only point inwards. The domain does not depend on any other project, and the application layer only depends on the domain and the contracts. The CLI only uses the contracts. Architecture tests check these rules. The most important decisions and their reasons are in the [decision records](docs/adr/README.md). Please add a record for a new decision of this kind.
- **Time:** Use `TimeProvider` and never the system clock. An architecture test checks this.
- **API:** The XML comments of endpoints, parameters, and values are part of the API reference, so they must not be missing. Also update [API-Endpoints.md](docs/api/API-Endpoints.md). A test compares its examples with the real responses.
- **Database:** Every change of the model needs a migration. Then change its `Up` method, so every step can be repeated (see `RepeatableChanges` and [record 9](docs/adr/0009-repeatable-migrations.md)). Set `ConnectionStrings__DefaultConnection` (no database connection is made) and run:
  ```bash
  dotnet ef migrations add <Name> --project src/Infrastructure/Elementum.Infrastructure --output-dir Outbound/Data/Migrations
  ```
- **Tests:** Every change needs tests. For a bug, first write a test that fails because of it. Each test starts with a comment that says what it checks and why (RIGHT-BICEP), followed by Arrange, Act, and Assert. Tests must not wait for real time without a limit, and they must not use real systems.
- **Style:** The rules are in `.editorconfig`. `dotnet format` fixes most violations.

## Before a pull request

```bash
dotnet build Elementum.slnx -c Release   # Also checks the analyzers and the code style
dotnet test Elementum.slnx
dotnet format Elementum.slnx --verify-no-changes
```

The CI runs [further checks](README.md#running-automated-tests), e.g. for the test coverage and the quality of the tests. They also work locally.

## Releases

1. In the [changelog](CHANGELOG.md), replace `Unreleased` with the version and the date, for example `1.0.0 - 2026-12-01`. Add a new, empty section `Unreleased` above it.
2. When this is on `main`, create and push a tag, for example:
   ```bash
   git tag v1.0.0
   git push origin v1.0.0
   ```
3. The [release workflow](.github/workflows/release.yml) runs all checks and builds the images of the API and the Worker. Each image contains a list of its contents (SBOM). The workflow tests exactly these images on amd64 and arm64, and only then adds their tags (`1.0.0`, `1.0`, `1`, and `latest`). To see the contents of an image, run:
   ```bash
   docker buildx imagetools inspect ghcr.io/meelinaa/elementum-api:1.0.0 --format '{{ json (index .SBOM "linux/amd64").SPDX }}'
   ```
4. Create a release for the tag on GitHub, with the changes from the changelog.

## Commits

Use [Conventional Commits](https://www.conventionalcommits.org/) in English, for example `fix(api): reject invalid query values`. The text below explains what changes and why. Mark a breaking change with `!`, for example `refactor(api)!: ...`, and describe it in the [changelog](CHANGELOG.md).
