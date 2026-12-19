# SharpId

A standalone OpenID Connect server for .NET 10. Pull the image, set a few configuration values and use it as the identity provider for your applications.

Ready for production use from v1.0.0. See [the design](docs/design.md) for scope.

## Features

- Authorization Code with PKCE, refresh token rotation and Client Credentials, built on OpenIddict
- PostgreSQL or SQL Server
- In-memory or Redis cache
- Encrypted personal data at rest
- Runs on Docker, Docker Swarm and Kubernetes, as `ghcr.io/seckinpullu/sharpid` for amd64 and arm64

## Quick start

Runs SharpId behind Caddy with PostgreSQL, Redis and Mailpit on one host:

```bash
cd deploy/compose
cp .env.example .env
```

Fill in `POSTGRES_PASSWORD` and `SHARPID_MASTER_SECRET` in `.env` with values from `openssl rand -hex 32`, and back up the master secret: losing it makes encrypted data unrecoverable. Then start it:

```bash
docker compose up -d
```

With `SHARPID_HOST=localhost` the server answers at `https://localhost` with a certificate from Caddy's internal CA; set it to your domain for a Let's Encrypt certificate.

## Documentation

- [Deployment](docs/deployment.md): TLS proxy, upgrades, backups, and the Compose, Swarm and Kubernetes samples
- [Configuration reference](docs/configuration.md): every setting
- [Design](docs/design.md) and [decision records](docs/adr)

## Development

Requires the .NET 10 SDK and Docker. Integration tests start their own databases with Testcontainers.

`appsettings.Development.json` holds development-only values.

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
