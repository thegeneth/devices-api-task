# Devices API

A production-ready REST API for managing device resources, built with .NET 9 and C# 13.

## Features

- Full CRUD operations for devices
- Full and partial updates
- Optional pagination on list endpoints (`?page=1&pageSize=20`)
- Domain validations:
  - Creation time is immutable
  - Name and Brand cannot be changed when device is in use
  - In-use devices cannot be deleted
- PostgreSQL persistence
- OpenAPI / Swagger documentation
- Containerized with Docker Compose
- Health checks
- Structured error handling

## Tech Stack

- .NET 9 / C# 13
- ASP.NET Core Minimal APIs
- Entity Framework Core + PostgreSQL
- FluentValidation
- Swagger / OpenAPI
- Docker & Docker Compose

## Prerequisites

- Docker & Docker Compose
- (Optional) .NET 9 SDK for local development

## Running the Application

### With Docker Compose (Recommended)

```bash
docker compose up --build
```

The API will be available at: `http://localhost:8080`

Swagger UI: `http://localhost:8080/swagger`

Health check: `http://localhost:8080/health`

### Local Development (requires .NET 9 SDK + PostgreSQL)

1. Update `appsettings.Development.json` with your connection string if needed.
2. Run migrations or rely on `EnsureCreated`.
3. `dotnet run --project src/DevicesApi`

## API Endpoints

| Method | Endpoint                  | Description                  |
|--------|---------------------------|------------------------------|
| POST   | `/api/devices`            | Create a new device          |
| GET    | `/api/devices`            | List all devices             |
| GET    | `/api/devices/{id}`       | Get a single device          |
| GET    | `/api/devices/brand/{brand}` | Filter by brand           |
| GET    | `/api/devices/state/{state}` | Filter by state          |
| PUT    | `/api/devices/{id}`       | Full/partial update          |
| PATCH  | `/api/devices/{id}`       | Partial update               |
| DELETE | `/api/devices/{id}`       | Delete a device              |

### Example Requests

**Create:**
```json
POST /api/devices
{
  "name": "iPhone 16",
  "brand": "Apple",
  "state": "Available"
}
```

**Update (partial):**
```json
PUT /api/devices/{id}
{
  "state": "InUse"
}
```

## Testing

Tests are located in `tests/DevicesApi.Tests`.

```bash
dotnet test
```

The test project uses xUnit and covers service layer validations and basic repository behavior.

## Future Improvements

- Add proper EF Core migrations instead of `EnsureCreated`
- Implement JsonPatch for true PATCH semantics
- Add pagination, sorting, and filtering on list endpoints
- Authentication & Authorization (JWT / API Keys)
- Caching (Redis) for read-heavy endpoints
- Structured logging with Serilog + correlation IDs
- Rate limiting
- Integration tests using Testcontainers
- Soft delete support
- Audit fields (UpdatedAt, CreatedBy, etc.)
- API versioning
- Observability (OpenTelemetry)

## Project Structure

```
src/DevicesApi/
├── Data/           # DbContext & Repository
├── Endpoints/      # Minimal API endpoints
├── Middleware/     # Exception handling
├── Models/         # Domain & DTOs
├── Services/       # Business logic
├── Validators/     # FluentValidation
├── Program.cs
└── Dockerfile
```

## License

This project is provided as a coding challenge solution.
