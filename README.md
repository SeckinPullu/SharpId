# SharpId

A standalone OpenID Connect server for .NET 10. Pull the image, set a few configuration values and use it as the identity provider for your applications.

> Under active development and not ready for production. See [the design](docs/design.md) for scope and the [delivery slices](docs/design.md#delivery-slices) for progress.

## Features planned for v1

- Authorization Code with PKCE, refresh token rotation and Client Credentials, built on OpenIddict
- PostgreSQL or SQL Server
- In-memory or Redis cache
- Encrypted personal data at rest
- Runs on Docker, Docker Swarm and Kubernetes

## Development

Requires the .NET 10 SDK and Docker. Integration tests start their own databases with Testcontainers.

`appsettings.Development.json` holds development-only values. Production needs its own `Encryption__MasterSecret`; losing it makes encrypted data unrecoverable:

```bash
openssl rand -base64 32
```

Start the local dependencies, then run the API:

```bash
docker compose -f docker-compose.dev.yml up -d
```

```bash
dotnet run --project src/API/SharpId.Api
```

To run the server from its Docker image and try the features by hand, follow [docs/manual-testing.md](docs/manual-testing.md).

Build and test:

```bash
dotnet build SharpId.slnx
```

```bash
dotnet test --solution SharpId.slnx
```

## License

[Apache-2.0](LICENSE)
