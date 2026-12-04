# Contributing

## Setup

Requirements: .NET 9 SDK and Docker. Integration tests start PostgreSQL with Testcontainers; without Docker, point
them to any PostgreSQL server with `DEVICES_TEST_CONNECTION_STRING`.

```bash
dotnet tool restore
dotnet build
dotnet test
```

## Conventions

- Branch from `main`; open a pull request; CI must be green (build, tests, coverage, container smoke test, scans).
- Commit messages: `type: summary` (`feat`, `fix`, `test`, `docs`, `ci`, `chore`, `refactor`), with a body that
  explains why.
- Business rules live in `Domain`, use cases in `Application`, EF Core in `Infrastructure`, HTTP in `Api`. The
  architecture tests fail if a dependency points the wrong way.
- Expected failures map to problem details in `GlobalExceptionHandler`; never return exception details.
- Contract changes: regenerate the OpenAPI snapshot and say so in the pull request.

## Database changes

```bash
dotnet ef migrations add <Name> -p src/DevicesApi -o Infrastructure/Persistence/Migrations
```

Migrations must be reversible (`Down`) and backward compatible with the previous API version (expand, migrate,
contract). The integration suite rolls every migration back and re-applies it.

## Security

Report vulnerabilities privately; see [SECURITY.md](SECURITY.md).
