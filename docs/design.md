# SharpId design

Approved v1 design. Changing anything here needs the owner's confirmation.

## Product

- A standalone OpenID Connect server. Pull the image, set the required configuration, use it.
- One deployment holds one user pool and any number of clients. Multi-tenancy is out of scope.
- v1 includes register, login, logout, email confirmation, password reset, lockout, roles and claims, TOTP MFA and a JSON Admin API.
- v1 excludes external login, SMS verification, an admin UI, OpenTelemetry, a database audit log, a Helm chart and non-database log sinks such as Graylog.

### Required configuration

```text
Database__Provider=PostgreSql|SqlServer
Database__ConnectionString=...
Encryption__MasterSecret=...
Server__Issuer=https://auth.example.com
```

## Solution structure

```text
SharpId.slnx
src/
  Core/            SharpId.Domain
  Application/     SharpId.Application
  Infrastructure/  SharpId.Persistence
                   SharpId.Persistence.PostgreSql
                   SharpId.Persistence.SqlServer
                   SharpId.Infrastructure
  API/             SharpId.Api
tests/
                   SharpId.Domain.UnitTests
                   SharpId.Application.UnitTests
                   SharpId.Infrastructure.UnitTests
                   SharpId.Architecture.Tests
                   SharpId.Api.IntegrationTests
```

The slnx has the solution folders `Core`, `Application`, `Infrastructure`, `API` and `Tests`.

| Project | Holds |
|---|---|
| `SharpId.Domain` | Entities and domain rules |
| `SharpId.Application` | Services, DTOs, validators, options, Mapster registers, `IRepository` contracts, `IUnitOfWork`, abstractions for crypto, cache and email |
| `SharpId.Persistence` | `SharpIdDbContext`, repositories, EF configurations, value converters |
| `SharpId.Persistence.PostgreSql`, `.SqlServer` | Provider migrations |
| `SharpId.Infrastructure` | Crypto, cache, email, OpenIddict server setup, background jobs |
| `SharpId.Api` | MVC controllers, Razor views, JSON API controllers, composition root |

## Application conventions

- Plain service classes, without a mediator.
- FluentValidation for user input. Configuration options use DataAnnotations and fail at startup.
- Mapster with `IRegister` classes, entity to DTO only. Creating and updating go through Domain methods, which blocks mass assignment. A unit test runs `TypeAdapterConfig.Compile()`.
- Expected failures return `Result<T>`; the API turns them into `ProblemDetails`.
- JSON routes use `/api/v1/...`. JSON helpers of the login UI, such as `/account/validate-email`, live under `/account`, are unversioned and stay out of Scalar.
- Repositories derive from `IRepository<TEntity>`, return materialized results and never save. `IUnitOfWork.SaveChangesAsync` saves.
- Every write goes through tracked entities and `IUnitOfWork`, without `ExecuteUpdate`, `ExecuteDelete` or raw SQL outside migrations. Concurrent writers are settled by unique constraints or concurrency tokens, which `IUnitOfWork` reports as `UniqueConstraintViolationException` and `ConcurrencyConflictException`. OpenIddict's stores manage their own writes ([ADR-0001](adr/0001-openiddict-ef-core-stores.md)).
- Repository contracts and `IUnitOfWork` live in `SharpId.Application.Abstractions.Persistence`.
- Controllers exchange DTOs with Application services and never touch Domain entities.
- `SharpId.Application` references only Domain, Mapster, FluentValidation and the DI and logging abstractions.

### DbContext access

`SharpIdDbContext` is reachable from these places only:

- Repository classes in `SharpId.Persistence.Repositories`.
- `SharpId.Persistence.Context`, which holds the DbContext, the `IUnitOfWork` implementation, the migration runner and DbContext registration.
- Migration classes and design-time factories in each provider project's `Migrations` namespace.
- OpenIddict's EF Core stores ([ADR-0001](adr/0001-openiddict-ef-core-stores.md)).

## Protocol

- OpenIddict, with its EF Core stores ([ADR-0001](adr/0001-openiddict-ef-core-stores.md)). `SharpId.Application` stays free of OpenIddict and manages clients through its own abstraction.
- Authorization Code with mandatory PKCE (`S256` only), refresh token rotation, Client Credentials, discovery, `userinfo` and `id_token`. Implicit and Password grants stay disabled, and v1 has no introspection or revocation endpoint.
- Endpoints: `/connect/authorize`, `/connect/token`, `/connect/userinfo`, `/connect/endsession`, `/.well-known/openid-configuration` and `/.well-known/jwks`.
- Clients authenticate at the token endpoint with `client_secret_basic` or `client_secret_post`; public clients rely on PKCE alone.
- Access tokens are signed, unencrypted JWTs so resource servers can validate them with JWKS. Their claims are `sub`, `scope`, `client_id` and `role`, plus `aud` from the resources of the granted scopes. `role` and `aud` arrive with Slice 7.
- Personal data reaches clients only through `id_token` and `userinfo`, and only for the granted scopes: `email`, `profile` and `phone`.
- Default lifetimes, all configurable: authorization code 5 minutes (`Tokens__AuthorizationCodeLifetime`, 30 seconds to 10 minutes), access token 15 minutes (`Tokens__AccessTokenLifetime`, 1 minute to 1 day, also used for the `id_token`), refresh token 14 days (`Tokens__RefreshTokenLifetime`, 1 hour to 90 days, longer than the access token). Startup fails outside these ranges.
- Refresh tokens are issued only for the `offline_access` scope and only to clients with the `refresh_token` grant permission, public clients included. `offline_access` goes through consent like any other scope, without requiring `prompt=consent`.
- Refresh tokens rotate: every use returns a new one, and the lifetime slides without an absolute cap. A reused refresh token is rejected without leeway, and every token of its authorization is revoked; the consent itself stays.
- Code and refresh token exchanges check that the user still exists and is active, answering `invalid_grant` otherwise, and re-read the user's claims for the new `id_token` while keeping `auth_time`. Ending the browser session leaves refresh tokens untouched.
- Client Credentials is for confidential clients. The access token's `sub` is the `client_id`; no `id_token` or refresh token is issued, and `openid`, `email`, `profile`, `phone` and `offline_access` are rejected with `invalid_scope`.
- Consent is set per client: `Explicit` by default, `Implicit` for first-party apps. A consent is stored as a permanent OpenIddict authorization and asked again only for new scopes or `prompt=consent`.
- `prompt=login` and `max_age` make the user enter the password again, and the `id_token` always carries `auth_time`. Whoever holds the browser can edit the authorization URL, so clients that need a fresh sign-in check `auth_time`, as OpenID Connect requires.
- Authorization rejects a client with an unsupported consent type before asking the user to sign in. Authorization and `userinfo` check that the user still exists and is active.
- Ending a session needs a confirmation unless a valid `id_token_hint` names the signed-in user. An invalid end session request, such as one with an unregistered `post_logout_redirect_uri`, lands on the login page without signing out.

## Users

- A `User` entity in Domain, without ASP.NET Core Identity ([ADR-0002](adr/0002-custom-user-entity.md)).
- `IPasswordHasher` backed by Microsoft's `PasswordHasher` (PBKDF2), at least 210,000 iterations, configurable. Hashes are upgraded on login.
- `Registration__Enabled` defaults to on. When off, the register routes return 404 and users are created through the Admin API.
- Passwords are 8 to 128 characters with an uppercase letter, a lowercase letter, a digit and a special character. Sign-in checks only the maximum length.
- The registration form takes email, password and confirmation. While the user types, `/account/validate-email` marks the email as available or not; submitting checks it again, and a successful registration signs the user in.
- Inactive users cannot sign in and are told the same as an unknown email.
- Phone numbers stay unverified in v1.

## Login UI

- MVC controllers and Razor views in `SharpId.Api`, with the product name, logo and colors set by configuration. `Branding__Name` names the product on every page and defaults to `SharpId`.
- `.resx` localization with English as default and Turkish included, selected by `Accept-Language`.
- Antiforgery on every form and on the UI's JSON helpers.
- Login errors keep account existence hidden. Registration tells whether an email is taken ([ADR-0005](adr/0005-registration-reveals-taken-emails.md)).
- The session cookie `__Host-sharpid` is HttpOnly, Secure and SameSite=Lax, lasts for the browser session with 8 hours of sliding expiration, and holds `sub` only. With `Server__RequireHttps` off, the session and antiforgery cookies drop the `__Host-` prefix and the Secure flag so plain HTTP development works.

## Personal data encryption

See [ADR-0003](adr/0003-field-encryption-and-blind-index.md).

- **Encrypted with AES-256-GCM:** email, phone, first name, last name, TOTP secret.
- **Stored as hashes only:** MFA recovery codes, password reset tokens, email confirmation tokens.
- `Encryption__MasterSecret` is the root and must be at least 32 bytes; `openssl rand -base64 32` makes a suitable value. HKDF-SHA256 derives separate encryption and blind index keys and a 4-byte key id.
- A stored value is `base64(format | key id | nonce | ciphertext | tag)`. The key id is the key version, and because it comes from the secret it stays stable across rotation.
- Each encrypted property has a fixed context such as `User.Email`. The context and the header are authenticated, so moving a ciphertext to another column or editing its header fails decryption. Contexts never change once data exists.
- A query that compares, sorts or transforms an encrypted property throws instead of silently matching ciphertext. Null checks and plain projections are allowed.
- Blind indexes use HMAC-SHA256 and allow exact-match lookup only. `IUserRepository.FindByEmailAsync` computes the index itself.
- EF `ValueConverter`s in Persistence call `IFieldEncryptor`, so Application and Domain see plaintext. Entity configurations mark properties with `IsEncrypted("<context>")`.
- Startup fails when the secret is missing or too short. Samples supply it through a Kubernetes or Docker Secret; a ConfigMap also works since it maps to the same key.

### Secret rotation

Set the new value in `Encryption__MasterSecret` and move the old one to `Encryption__PreviousSecrets__0`. A background job re-encrypts records, recomputes blind indexes and rewraps signing and Data Protection keys. Lookups check the hashes of all active keys until the job finishes, so there is no downtime.

## Database

- `Database__Provider` selects the provider. Each has its own migrations project.
- `Database__AutoMigrate` defaults to on and runs migrations at startup. Failed attempts retry for about 25 seconds, so replicas can race to create a missing database and the server can still be starting.
- On SQL Server, several replicas creating a missing database together can take about a minute, because EF Core's `ALTER DATABASE` waits for the other connections and then times out before the retry succeeds. Later starts are not affected.
- A malformed connection string stops startup with an error that does not repeat its contents.

## Cache

- `ICacheService` in Application over `IDistributedCache`. `Cache__Provider=Memory|Redis`, default `Memory`.
- The cache holds re-readable data such as clients and scopes. Security state such as token revocation and lockout counters has the database as its source of truth, so `Memory` with several replicas risks brief staleness only.

## Keys

- Signing, encryption and Data Protection keys are generated on first start, encrypted with the master secret, stored in the database and rotated periodically ([ADR-0004](adr/0004-keys-in-database.md)).
- Signing uses RSA-2048 with RS256 and encryption uses AES-256. Each replica reads the server keys at start and again every hour; until the first read every request except `/health/*` returns 503, and a failed later read keeps the keys in memory.
- Signing and encryption keys are renewed every 90 days. A new signing key appears in JWKS 2 days before it signs, so resource servers caching JWKS learn it first; a new encryption key and the first keys are used at once. Which key is in use follows from the keys' creation times.
- A retired key is deleted once its successor has been in use for `Tokens__RefreshTokenLifetime` plus a day, since refresh tokens and codes are signed and encrypted with it. Shortening the lifetime therefore invalidates older refresh tokens sooner.
- When no key is fit for use, for example after a long stop, a new one is created and used at once.
- Data Protection rotates its own keys every 90 days through the database key store.
- A mounted certificate can replace the signing key: `Keys__SigningCertificates__N__CertificatePath` and `__KeyPath` (PEM), or `__PfxPath` and `__PfxPassword`. Entry 0 signs and the others are published in JWKS for verification, so operators roll certificates over through the list. Certificates are read at startup only, and a missing, unreadable, non-RSA, shorter than 2048 bits or expired one stops startup.
- With a certificate, encryption keys stay in the database and keep rotating, while database signing keys are neither used, published nor rotated. Switching between a certificate and database signing keys therefore invalidates tokens signed with the previous one.

## Background jobs

`BackgroundService`s, with a database lease so one replica runs a job at a time. Jobs: token pruning, key rotation, secret rotation, log retention.

- A `JobLeases` row per job holds `Holder`, `LockedUntil`, `NextRunAt` and a `Version` concurrency token. Each replica checks about once a minute, with jitter, and takes a due, unlocked lease; the replica that loses the race gets a concurrency conflict. A job without a row runs at once.
- The lock lasts 5 minutes and is renewed every minute while the job runs; a lost lease cancels the run. A finished run is due again after the job's interval, a failed one after 5 minutes, and a replica that stops releases its lease.
- Time comes from the application clock, and the lock length absorbs clock differences between replicas.
- Jobs start once the server keys are loaded. Failures are logged as warnings and leave `/health/ready` alone.
- Intervals are fixed: token pruning hourly, key rotation and log retention daily.
- Token pruning removes tokens and ad-hoc authorizations that are no longer valid and older than a day, through OpenIddict's managers. Permanent consents stay.

## Bootstrap and Admin API

- The Admin API manages clients, scopes, users and roles and requires the `sharpid.admin` scope.
- `Bootstrap__AdminClientSecret` creates the `sharpid-admin` Client Credentials client on first start. Without it the Admin API is disabled and everything else runs.
- `Bootstrap__Clients__N__...` declares clients that are created when missing and left untouched when present.
- `ApiDocs__Enabled` controls Scalar: on in Development, off in Production. Scalar lists JSON APIs only.

## Email

`Email__Provider=None|Smtp`, default `None`.

- `None`: email confirmation is optional, password reset is disabled, and startup logs a warning.
- `Smtp`: password reset is enabled and email confirmation is required.

## Abuse protection

- Account lockout stored in the database, effective across replicas.
- The built-in rate limiter on login, register, email validation and token endpoints, by IP. Counters are per replica, which is accepted because lockout is the primary defense.

## Logging

- Serilog writes to the console and to the selected database. The structure allows more sinks later.
- Sinks: `Serilog.Sinks.Postgresql.Alternative` and `Serilog.Sinks.MSSqlServer`, chosen by `Database__Provider`.
- Default level is `Information`; `Microsoft.*`, `System.*` and `OpenIddict.*` are `Warning`, since OpenIddict logs whole requests and tokens below that. Levels are configurable.
- Data Protection's warning that keys may be stored unencrypted is dropped, since the key column is encrypted.
- `Logging__Database__Enabled` defaults to on.
- An EF migration creates the `Logs` table, and the sink's auto-create stays off to avoid races between replicas.
- `Logging__RetentionDays` defaults to 30. A daily background job deletes older rows in batches of 1,000 through a repository, also while database logging is off.
- A failing log write never affects requests; the error goes to the console.
- Logs contain user IDs only: no personal data, passwords or tokens.

## Hosting

- HTTP on port 8080 behind a TLS-terminating proxy.
- `Server__Issuer` is required, must be a root URL without a path, and fixes discovery URLs regardless of the `Host` header.
- `Proxy__KnownNetworks` lists the CIDR ranges of proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` headers are trusted. No other address is trusted, loopback included, and without the setting no forwarded header is read.
- `Server__RequireHttps` defaults to on. Turning it off for local development logs a warning.
- Base image `aspnet:10.0-noble-chiseled-extra`, non-root and shell-less.
- `/health/live` checks nothing but the process. `/health/ready` fails while the database is unreachable or has pending migrations, or the server keys are not loaded.
- Samples for Compose (PostgreSQL, Redis, Mailpit), Swarm and Kubernetes.

## Testing

- **Unit:** xUnit and NSubstitute.
- **Architecture:** NetArchTest enforces the layering rules on every build.
- **Integration:** Testcontainers with real PostgreSQL, SQL Server and Redis, including the end-to-end Authorization Code Flow on both databases.

## Repository

- `main`, squash merged PRs, `feature/<issue>-<short-name>` branches, Conventional Commits.
- Central Package Management, nullable enabled, warnings as errors.
- Private during development, with Apache-2.0 from the start. CI builds and tests each PR and scans for secrets. `v*` tags publish amd64 and arm64 images to GHCR. The steps for going public are in `docs/public-release-checklist.md`.

## Delivery slices

| # | Slice | Contents |
|---|---|---|
| 1 | Skeleton | slnx, projects, build settings, architecture tests, CI |
| 2 | Foundation | Configuration validation, provider selection, migrations, Serilog, health checks, dev Compose |
| 3 | Encryption | `IFieldEncryptor`, blind index, value converters, secret validation |
| 4 | Users | `User`, register, login, logout, Razor UI, password hasher |
| 5 | OIDC core | Authorization Code with PKCE, consent, `userinfo`, keys in database |
| 6 | Token lifecycle | Refresh rotation, Client Credentials, lease, token pruning, key rotation, mounted certificate, log retention |
| 7 | Admin API | `sharpid-admin`, declared clients, management endpoints, Scalar |
| 8 | Cache | `ICacheService`, Memory, Redis |
| 9 | Email | SMTP, email confirmation, password reset |
| 10 | Hardening | Lockout, rate limiting, TOTP MFA, recovery codes |
| 11 | UI | Localization, branding |
| 12 | Secret rotation | Re-encryption, blind index and key rewrap |
| 13 | Distribution | Image, GHCR, Compose, Swarm, Kubernetes samples, docs |

Production use needs slices 9 to 12 complete.
