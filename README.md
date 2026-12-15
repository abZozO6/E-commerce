# Ecommerce Backend API

ASP.NET Core 8 Web API using Dapper, raw SQL Server queries, JWT Bearer authentication, and layered architecture (`Ecommerce.Core`, `Ecommerce.Application(BAL)`, `Ecommerce.Infrastructure(DAL)`, `Ecommerce.Api`).

## Local Development Setup

### 1. Local Configuration (`appsettings.Development.json`)

`Ecommerce.Api/appsettings.Development.json` is ignored by Git (`.gitignore`) so local overrides and secrets are never committed.

After cloning the repository, create your local development config from the example template:

```powershell
Copy-Item Ecommerce.Api\appsettings.Development.example.json Ecommerce.Api\appsettings.Development.json
```

The example file configures the default local frontend CORS origins:

- `http://localhost:5173` (Vite)
- `http://localhost:3000` (React / CRA / Next)

Configure your JWT signing secret via .NET User Secrets (`dotnet user-secrets set "JwtSettings:Key" "<at-least-32-bytes>" --project Ecommerce.Api`) rather than committing secrets to JSON files. In non-Development environments, provide the signing key via the `JwtSettings__Key` environment variable (or a secret provider).

### 2. HTTPS and CORS in Development

`Ecommerce.Api` keeps `app.UseHttpsRedirection()` enabled. Depending on which launch profile you run in `Ecommerce.Api/Properties/launchSettings.json`:

- **`https` profile (`https://localhost:7272;http://localhost:5000`):** Frontend applications must call **`https://localhost:7272`** directly. Calling `http://localhost:5000` triggers a `307` HTTP-to-HTTPS redirect before CORS runs, which browsers reject on `OPTIONS` preflight requests.
- **`http` profile (`http://localhost:5000` only):** Plain HTTP calls to `http://localhost:5000` work directly without redirection.

## Staging and Production CORS Configuration

`Ecommerce.Api/appsettings.json` intentionally sets `"Cors": { "AllowedOrigins": [] }` (fail-closed, no wildcard or localhost fallback). Both **Staging** and **Production** environments must configure explicit frontend origins via environment variables (or a deployment secret/config provider / environment-specific config):

**Staging example (environment variables):**

```text
ASPNETCORE_ENVIRONMENT=Staging
Cors__AllowedOrigins__0=https://staging-shop.example.com
Cors__AllowedOrigins__1=https://staging-admin.example.com
```

**Production example (environment variables):**

```text
ASPNETCORE_ENVIRONMENT=Production
Cors__AllowedOrigins__0=https://shop.example.com
Cors__AllowedOrigins__1=https://admin.example.com
```

Every origin must be a strict `http://host[:port]` or `https://host[:port]` URI without wildcards, paths, trailing slashes, userinfo, query strings, fragments, or port `0`.

## Running the Isolated CORS Test Suite

To verify CORS startup validation and HTTP behavior without connecting to SQL Server:

```powershell
dotnet run --project Ecommerce.Tests -- --cors-only
```
