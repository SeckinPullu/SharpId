# Configuration reference

Every setting SharpId reads. A test fails when a setting the server binds is missing here.

## How settings are read

Keys are written in environment variable form, `Section__Key`. The same key is `Section:Key` in `appsettings.json` or on the command line.

Sources, later ones winning:

1. `appsettings.json` and `appsettings.{Environment}.json`
2. Files in `/run/secrets`
3. Environment variables
4. Command line arguments

Each file in `/run/secrets` holds one setting: the file name is the key, with `__` between sections, and the content is the value. A trailing newline is dropped. Docker and Swarm secrets mount there, and so do Kubernetes secret volumes mounted at `/run/secrets`, so a secret never needs to be an environment variable:

```text
/run/secrets/Encryption__MasterSecret
/run/secrets/Database__ConnectionString
```

The directory is fixed and optional, and subdirectories are skipped.

Collections use an index for `N`, starting at 0: `Proxy__KnownNetworks__0`, `Proxy__KnownNetworks__1`. A collection inside a collection has its own index, as in `Bootstrap__Clients__0__Scopes__2`.

Durations are `hh:mm:ss` or `d.hh:mm:ss`: `00:15:00` is 15 minutes and `1.00:00:00` is a day. Booleans are `true` or `false`.

Startup stops with an error naming the setting when a value is missing, malformed or out of range.

## Required

| Key | Description |
|---|---|
| `Database__Provider` | See [Database](#database) |
| `Database__ConnectionString` | See [Database](#database) |
| `Encryption__MasterSecret` | See [Encryption](#encryption) |
| `Server__Issuer` | See [Server](#server) |

Behind a TLS proxy, `Proxy__KnownNetworks__N` is required too: see [Proxy](#proxy).

## Server

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Server__Issuer` | none, required | absolute `https` URL without path, query or fragment; `http` only with `Server__RequireHttps` off | The public URL of the server. Fixes discovery URLs and email links whatever the `Host` header says |
| `Server__RequireHttps` | `true` | `true`, `false` | Off allows a plain HTTP issuer and drops the `__Host-` prefix and the `Secure` flag from cookies. For local development only; turning it off logs a warning |

## Proxy

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Proxy__KnownNetworks__N` | empty | CIDR range, such as `10.0.0.0/8` | Proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` are trusted. No other address is trusted, loopback included. Without an entry no forwarded header is read, so the server sees plain HTTP and the proxy's address for every client |

## Database

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Database__Provider` | none, required | `PostgreSql`, `SqlServer` | The database and its migrations. Also selects the log sink |
| `Database__ConnectionString` | none, required | ADO.NET connection string of the provider | A malformed value stops startup without repeating its contents |
| `Database__AutoMigrate` | `true` | `true`, `false` | Applies pending migrations at startup, retrying for about 25 seconds |

## Encryption

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Encryption__MasterSecret` | none, required | at least 32 bytes in UTF-8 | The root of every encryption and blind index key. `openssl rand -hex 32` makes a suitable value of 64 characters. Losing it makes personal data and server keys unrecoverable |
| `Encryption__PreviousSecrets__N` | empty | at least 32 bytes in UTF-8, unique, not equal to `Encryption__MasterSecret` | Replaced master secrets that still decrypt and find records while the `secret-rotation` job re-encrypts them. To rotate, set the new value in `Encryption__MasterSecret` and move the old one here; remove it once the job logs that it can go. See [Secret rotation](design.md#secret-rotation) |

## Cache

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Cache__Provider` | `Memory` | `Memory`, `Redis` | Use `Redis` with more than one replica, since each replica's memory cache can serve a changed client for up to `Cache__EntryLifetime` |
| `Cache__ConnectionString` | none | StackExchange.Redis connection string | Required for `Redis` |
| `Cache__InstanceName` | `sharpid:` | non-empty | Prefixes every Redis key, so deployments can share one Redis |
| `Cache__EntryLifetime` | `00:05:00` | `00:00:10` to `01:00:00` | How long an entry lives |

## Keys

Without an entry, signing keys are generated, stored in the database and rotated.

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Keys__SigningCertificates__N__CertificatePath` | none | path to a PEM certificate | Used with `KeyPath` |
| `Keys__SigningCertificates__N__KeyPath` | none | path to a PEM private key | Used with `CertificatePath` |
| `Keys__SigningCertificates__N__PfxPath` | none | path to a PKCS#12 file | Instead of the PEM pair |
| `Keys__SigningCertificates__N__PfxPassword` | none | | The password of the PKCS#12 file |

Entry 0 signs and the others are published in JWKS for verification. Publish a new certificate as a further entry for 2 days before making it entry 0; the steps are in the [README](../README.md#signing-keys-and-certificates). Certificates are read at startup; a missing, unreadable, non-RSA, shorter than 2048 bits or expired one stops startup.

## Tokens

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Tokens__AuthorizationCodeLifetime` | `00:05:00` | `00:00:30` to `00:10:00` | |
| `Tokens__AccessTokenLifetime` | `00:15:00` | `00:01:00` to `1.00:00:00` | Also the `id_token` lifetime |
| `Tokens__RefreshTokenLifetime` | `14.00:00:00` | `01:00:00` to `90.00:00:00`, longer than the access token | Slides with every rotation. Retired server keys are kept this long plus a day |

## Bootstrap

What exists from the first start. Declared clients and scopes are created when missing and left untouched when present.

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Bootstrap__AdminClientSecret` | none | at least 32 characters | Creates the `sharpid-admin` client, or resets its secret when it differs. Without it the Admin API answers 404 |
| `Bootstrap__Clients__N__ClientId` | none, required | `^[a-z0-9][a-z0-9._-]{0,99}$` | |
| `Bootstrap__Clients__N__DisplayName` | none | text | |
| `Bootstrap__Clients__N__Type` | none, required | `Public`, `Confidential` | |
| `Bootstrap__Clients__N__ClientSecret` | none | at least 32 characters | Required for `Confidential`, not allowed for `Public` |
| `Bootstrap__Clients__N__ConsentType` | `Explicit` | `Explicit`, `Implicit` | `Implicit` skips the consent page, for first-party clients |
| `Bootstrap__Clients__N__GrantTypes__N` | none | `authorization_code`, `refresh_token`, `client_credentials` | |
| `Bootstrap__Clients__N__Scopes__N` | none | existing or declared scope names | Not `openid`, `email`, `profile`, `phone`, `offline_access` or a user-only scope with `client_credentials` alone. For a client that already exists, a user-only scope only logs a warning instead of stopping startup |
| `Bootstrap__Clients__N__RedirectUris__N` | none | absolute URI without fragment | Required for `authorization_code`. `https`, `http` on a loopback host or a private-use scheme; other `http` URIs need `Server__RequireHttps` off |
| `Bootstrap__Clients__N__PostLogoutRedirectUris__N` | none | as redirect URIs | |
| `Bootstrap__Scopes__N__Name` | none, required | `^[a-z0-9][a-z0-9._:-]{0,99}$`, not starting with `sharpid.` | |
| `Bootstrap__Scopes__N__DisplayName` | none | text | Shown on the consent page |
| `Bootstrap__Scopes__N__Description` | none | text | Shown on the consent page |
| `Bootstrap__Scopes__N__Resources__N` | none | as scope names, not `sharpid`, or an absolute `https` URL of at most 500 characters without a fragment | The `aud` of access tokens granting the scope. Kept exactly as written; `http` URLs need a loopback host and `Server__RequireHttps` off |
| `Bootstrap__Scopes__N__UserOnly` | `false` | `true`, `false` | `true` refuses the scope for Client Credentials. Applies only when the scope is created; change a stored scope through the Admin API |

## Client metadata documents

Lets clients sign users in with the https URL of their metadata document as `client_id`, as AI clients do. SharpId fetches the document itself, directly and without the system proxy, so it needs outbound HTTPS to the allowed hosts.

| Key | Default | Allowed | Description |
|---|---|---|---|
| `ClientMetadata__Enabled` | `false` | `true`, `false` | While off, a `client_id` that is a URL is refused, stored clients included |
| `ClientMetadata__AllowedHosts__N` | none | a lowercase host such as `claude.ai`, or `host:port` | Hosts a `client_id` may name, compared exactly: subdomains need their own entry, and without a port only 443 is allowed. At least one is required while enabled. Hosts on private or other special-use addresses are always refused |
| `ClientMetadata__AllowedScopes__N` | none | scope names, not starting with `sharpid.` | Scopes these clients may request besides `offline_access`. List `openid` too for an `id_token` |

## Registration

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Registration__Enabled` | `true` | `true`, `false` | Off, the register routes answer 404 and users are created through the Admin API |

## Password hashing

| Key | Default | Allowed | Description |
|---|---|---|---|
| `PasswordHashing__Iterations` | `210000` | 210,000 or more | PBKDF2 iterations. Hashes are upgraded at the next sign-in |

## Lockout

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Lockout__MaxFailedAttempts` | `5` | `3` to `20` | Wrong passwords or MFA codes that lock the user |
| `Lockout__Duration` | `00:15:00` | `00:01:00` to `1.00:00:00` | |
| `Lockout__FailureWindow` | `01:00:00` | `00:01:00` to `1.00:00:00` | A failure longer than this after the previous one starts the count again |

## Rate limiting

Per client IP and per replica.

| Key | Default | Allowed | Description |
|---|---|---|---|
| `RateLimiting__Enabled` | `true` | `true`, `false` | |
| `RateLimiting__Account__PermitLimit` | `20` | `1` to `10000` | Requests per window to the account forms and `/account/validate-email` |
| `RateLimiting__Account__Window` | `00:01:00` | `00:00:01` to `01:00:00` | |
| `RateLimiting__Token__PermitLimit` | `120` | `1` to `10000` | Requests per window to `/connect/token`. Raise it for hosted AI clients, which call from a few shared addresses: 120 a minute carry roughly 1,800 concurrently active users per address with 15-minute access tokens |
| `RateLimiting__Token__Window` | `00:01:00` | `00:00:01` to `01:00:00` | |
| `RateLimiting__ClientMetadata__PermitLimit` | `10` | `1` to `10000` | Metadata documents the authorize endpoint fetches per window for clients without a usable stored copy |
| `RateLimiting__ClientMetadata__Window` | `00:01:00` | `00:00:01` to `01:00:00` | |

## Email

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Email__Provider` | `None` | `None`, `Smtp` | `None` sends nothing: confirmation is optional and password reset is off |
| `Email__RequireConfirmation` | `false` | `true`, `false` | Users with an unconfirmed email get no session. Needs `Smtp` |
| `Email__From__Address` | none | email address | The sender. Required for `Smtp` |
| `Email__From__Name` | `Branding__Name` | text without control characters | |
| `Email__Smtp__Host` | none | host name | Required for `Smtp` |
| `Email__Smtp__Port` | `587` | `1` to `65535` | |
| `Email__Smtp__Username` | none | | Signs in to the server when set |
| `Email__Smtp__Password` | none | | Used with a username |
| `Email__Smtp__Security` | `StartTls`, or `SslOnConnect` on port 465 | `Auto`, `None`, `StartTls`, `SslOnConnect` | `Auto` uses STARTTLS only when offered. `None` suits local servers such as Mailpit |
| `Email__ConfirmationTokenLifetime` | `1.00:00:00` | `01:00:00` to `7.00:00:00` | |
| `Email__PasswordResetTokenLifetime` | `01:00:00` | `00:05:00` to `1.00:00:00` | |

## Branding

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Branding__Name` | `SharpId` | 1 to 64 characters without control characters | The product name on every page and in emails |
| `Branding__LogoPath` | none | path to a `.svg`, `.png`, `.webp` or `.ico` file of at most 512 KB | Read at startup and served at `/branding/logo` |
| `Branding__FaviconPath` | none | as the logo | Served at `/branding/favicon` |
| `Branding__AccentColor` | built-in accent | `#rrggbb` | The accent of the light color scheme |
| `Branding__AccentColorDark` | `Branding__AccentColor` | `#rrggbb` | The accent of the dark color scheme |

## Localization

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Localization__DefaultCulture` | `en` | `en`, `tr` | For browsers that match no supported language, and for the Admin API |

## API docs

| Key | Default | Allowed | Description |
|---|---|---|---|
| `ApiDocs__Enabled` | `true` in Development, `false` elsewhere | `true`, `false` | Serves `/openapi/v1.json` and Scalar at `/scalar` |

## Logging

| Key | Default | Allowed | Description |
|---|---|---|---|
| `Logging__Database__Enabled` | `true` | `true`, `false` | Writes logs to the `Logs` table of the database as well as the console |
| `Logging__RetentionDays` | `30` | `1` to `3650` | Older rows are deleted daily, also while database logging is off |
| `Serilog__MinimumLevel__Default` | `Information` | `Verbose`, `Debug`, `Information`, `Warning`, `Error`, `Fatal` | |
| `Serilog__MinimumLevel__Override__<Namespace>` | `Warning` for `Microsoft`, `System` and `OpenIddict` | as above | The level of one namespace, such as `Serilog__MinimumLevel__Override__Microsoft.AspNetCore`. OpenIddict logs whole requests and tokens below `Warning` |

## Host

Read by ASP.NET Core rather than SharpId.

| Key | Default | Description |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` | `Development` loads `appsettings.Development.json`, which holds local development values, and turns API docs on |
| `ASPNETCORE_HTTP_PORTS` | `8080` in the image | Keep 8080: the image health check probes that port |
