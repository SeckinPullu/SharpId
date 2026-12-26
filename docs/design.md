# SharpId design

Approved v1 design. Changing anything here needs the owner's confirmation.

## Product

- A standalone OpenID Connect server. Pull the image, set the required configuration, use it.
- One deployment holds one user pool and any number of clients. Multi-tenancy is out of scope.
- v1 includes register, login, logout, email confirmation, password reset, lockout, roles, TOTP MFA and a JSON Admin API.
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
| `SharpId.Infrastructure` | Crypto (TOTP and QR codes included), cache, email, OpenIddict server setup, background jobs |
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
- Clients, scopes and consents live in OpenIddict's stores, which Application reaches through `IClientDirectory`, `IClientRegistry`, `IScopeDirectory`, `IScopeRegistry` and `IConsentStore` in `SharpId.Application.Abstractions.Authorization` ([ADR-0001](adr/0001-openiddict-ef-core-stores.md)). [Metadata clients](#client-id-metadata-documents) are read and written through `IMetadataClientStore` in `SharpId.Application.Abstractions.ClientMetadata`.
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
- Clients authenticate at the token endpoint with `client_secret_basic` or `client_secret_post`; public clients rely on PKCE alone, which discovery lists as `none`.
- Access tokens are signed, unencrypted JWTs so resource servers can validate them with JWKS. Their claims are `sub`, `scope`, `client_id` and `role`, plus `aud`: the [requested resource](#resource-indicators), or without one the resources of the granted scopes, left out when those scopes have none. `aud` arrives with Slice 7 and `role` with Slice 7b.
- `role` lists the user's roles in the access token only, never in the `id_token` or `userinfo`, and code and refresh exchanges read it again. It is always a JSON array, even with one role, and is left out for a user without roles. Client Credentials tokens carry no `role`.
- `amr` (RFC 8176) lists in the `id_token` how the user signed in: `["pwd"]` for a password alone, `["pwd","otp","mfa"]` with an authenticator code and `["pwd","mfa"]` with a recovery code. It is always a JSON array, never in access tokens or `userinfo`, and like `auth_time` it describes the session that granted the authorization.
- Personal data reaches clients only through `id_token` and `userinfo`, and only for the granted scopes: `email`, `profile` and `phone`.
- Default lifetimes, all configurable: authorization code 5 minutes (`Tokens__AuthorizationCodeLifetime`, 30 seconds to 10 minutes), access token 15 minutes (`Tokens__AccessTokenLifetime`, 1 minute to 1 day, also used for the `id_token`), refresh token 14 days (`Tokens__RefreshTokenLifetime`, 1 hour to 90 days, longer than the access token). Startup fails outside these ranges.
- Refresh tokens are issued only for the `offline_access` scope and only to clients with the `refresh_token` grant permission, public clients included. `offline_access` goes through consent like any other scope, without requiring `prompt=consent`.
- Refresh tokens rotate: every use returns a new one, and the lifetime slides without an absolute cap. A reused refresh token is rejected without leeway, and every token of its authorization is revoked; the consent itself stays.
- Code and refresh token exchanges check that the user still exists and is active, answering `invalid_grant` otherwise, and re-read the user's claims for the new `id_token` while keeping `auth_time` and `amr`. Ending the browser session leaves refresh tokens untouched.
- Client Credentials is for confidential clients. The access token's `sub` is the `client_id`; no `id_token` or refresh token is issued, and `openid`, `email`, `profile`, `phone`, `offline_access` and [user-only scopes](#scopes) are rejected with `invalid_scope`, also when the client has the authorization code grant too.
- Consent is set per client: `Explicit` by default, `Implicit` for first-party apps. A consent is stored as a permanent OpenIddict authorization with the requested resource in its `Properties`, and asked again only for new scopes, another resource or `prompt=consent`. A consent without a resource, which includes those from before Slice 15, covers only requests without one.
- `prompt=login` and `max_age` make the user sign in again, with both steps for a user who has MFA ([Multi-factor authentication](#multi-factor-authentication)), and the `id_token` always carries `auth_time`. Whoever holds the browser can edit the authorization URL, so clients that need a fresh sign-in check `auth_time`, as OpenID Connect requires.
- An authorization request that cannot be answered at the redirect URI, because the client, the redirect URI or another parameter is refused, ends on the [error page](#login-ui) with status 400 and is never redirected. Errors that belong at the redirect URI, such as `login_required` or a refused consent, go there. The token and end session endpoints keep OpenIddict's responses.
- Authorization rejects a client with an unsupported consent type before asking the user to sign in. Authorization and `userinfo` check that the user still exists and is active.
- Ending a session needs a confirmation unless a valid `id_token_hint` names the signed-in user. An invalid end session request, such as one with an unregistered `post_logout_redirect_uri`, lands on the login page without signing out.

### Resource indicators

- A client can name the API it wants a token for with `resource` (RFC 8707) at the authorize and token endpoints, as MCP clients always do. The access token's `aud` is then exactly that string. Only absolute URIs can be requested, so a resource that is a plain name such as `orders-api` reaches `aud` through its scopes alone.
- SharpId decides from the stored scopes, read from the database on every request, instead of OpenIddict's static resource list and per-client resource permissions, which are turned off. Values are compared ordinally, exactly as stored: a trailing slash or another case is another resource.
- At the authorize endpoint, and for Client Credentials at the token endpoint:
  - more than one `resource`, or one that no stored scope lists: `invalid_target`;
  - a requested stored scope that does not list it: `invalid_scope`;
  - no requested scope that lists it, for example `openid` alone: `invalid_target`, since a client must not get an `aud` for an API it has no scope for.
- The description sent to the client is the same for an unknown resource and for one none of the scopes lists; the log has the reason. OpenIddict itself answers `invalid_request` to a value that is not an absolute URI or has a fragment. Like every request validation error, these errors of the authorize endpoint are shown on the [error page](#login-ui) and not sent to the redirect URI.
- The code and the refresh token carry the resource in a private claim that reaches no access token, `id_token` or `userinfo`. An exchange may repeat the resource or leave it out; another one, or any when the authorization request named none, gives `invalid_target`. So does an exchange whose scopes, after a refresh narrowed them, no longer include one that lists the resource.
- The check runs before the code or refresh token is redeemed, so a refused exchange uses up nothing and does not count as reuse.
- Without `resource`, `aud` lists the current resources of every granted scope, as before.

### Client ID metadata documents

An AI client signs users in without being registered: its `client_id` is an https URL, and SharpId reads the client's name and redirect URIs from the JSON document there (OAuth Client ID Metadata Document, draft-ietf-oauth-client-id-metadata-document-03). OpenIddict has no support for it, so SharpId implements it ([ADR-0012](adr/0012-client-id-metadata-documents.md)). Dynamic Client Registration and `private_key_jwt` stay out.

- `ClientMetadata__Enabled` defaults to off. While on, `ClientMetadata__AllowedHosts__N` needs at least one host, and discovery has `client_id_metadata_document_supported: true`; while off, discovery leaves it out. A host is compared exactly; without a port it allows 443 only, and `host:port` allows that port.
- A `client_id` that starts with `https://` is a metadata URL, and every other one works as before. The switch and the hosts are checked on every request at both endpoints, so turning the feature off or removing a host stops stored clients too.
- The URL has a path other than `/`, no query, fragment, user info or dot segments, and at most 100 characters. It must already be canonical: an uppercase host or a written `:443` is refused, never normalized, and URLs are compared as plain strings.

#### The document

- Accepted only with status 200 and a JSON object whose `client_id` equals the URL exactly. `client_name` is required, at most 200 characters, contains a letter or digit, and has no control or invisible characters; the zero width joiners some scripts need are the exception. At least one `redirect_uris` entry is required, and each is `https`, or `http` on a loopback host, without a fragment. OpenIddict cannot store a redirect URI whose query has an `iss` or a nameless parameter, so such a document is refused too.
- `token_endpoint_auth_method` is `none` or left out, and there is no `client_secret` or `client_secret_expires_at`. When present, `grant_types` includes `authorization_code` and `response_types` includes `code`. Other grant types are ignored, since the client only ever gets the authorization code and refresh token grants. The content type is not checked.
- `application_type: native` makes the port of a loopback redirect URI free, as RFC 8252 asks; the host and the path still have to match. For every other client the port must match too.
- Nothing the document points to is fetched, `logo_uri`, `client_uri` and `jwks_uri` included, and the logo is not shown.

#### Fetching

- The URL comes from anonymous requests, so the fetch is guarded against reaching internal services. The host name is resolved in the connection callback, every address it has must be public, and the connection goes to exactly a checked address. Refused are all special-use ranges of the IANA registries for IPv4 and IPv6, such as loopback, private, link-local, CGNAT and multicast; an IPv4-mapped or NAT64 address is judged by the IPv4 address inside it, and 6to4 is refused as a whole. No setting turns this off.
- The system proxy is ignored, since it would hide the address, so SharpId needs direct outbound HTTPS to the allowed hosts.
- No redirects, cookies, credentials or compression. The whole fetch, from DNS to the last byte, has 5 seconds, and more than 5 KB of body is refused whatever `Content-Length` says.
- Only `SharpId.Infrastructure.ClientMetadata` makes outbound HTTP requests, which an architecture rule enforces. The health probe, which asks its own process, is the one other user of an HTTP client.

#### Storage and freshness

- A metadata client is an OpenIddict application without a migration: public, `Explicit` consent, PKCE required. Its `Properties` hold `client_metadata` with the time of the last validation, the end of its freshness and whether a later check found the document invalid, which also marks it as a metadata client. These are read from the database on every request, never from the cache.
- A document stays fresh for as long as its HTTP cache headers say, but at least 5 minutes and at most 24 hours. Then the next request at either endpoint fetches it again. Failures and invalid documents are not remembered.
- A timeout, a DNS, connection or TLS failure, 429 and 5xx are temporary: the stored copy serves until 24 hours after its last successful validation, and while it does, the URL is tried at most once a minute per replica. After that, or without a stored copy, the token endpoint answers 503 with `temporarily_unavailable` and the authorize endpoint shows the error page with 503.
- An invalid or too large document, a redirect, any other status or a refused address stops the client at once with `invalid_client`, also a stored one. The stored copy is marked invalid for every replica, so it does not serve during a later temporary failure either, unless another replica validated it after the failed check began. The row and its grants stay and work again with the next valid document.
- The token endpoint never fetches for a client that is not stored and answers `invalid_client`. It never creates one either, so a client an admin deletes during its fetch stays deleted.
- New values replace the old ones. When the redirect URIs changed, the user is asked for consent again at the next authorization, while existing refresh tokens keep working and nothing is revoked: the consent carries a SHA-256 of the sorted redirect URIs in its `Properties`, which is compared at lookup, for metadata clients only.
- Requests for the same URL share one fetch per replica. When two replicas create the client at once, one creates it and the other uses the row, and a refresh that loses a race reads it again.
- SQL Server compares client IDs without case, so a URL that differs from a stored one only by case is refused with `invalid_client` there.

#### Scopes

- A metadata client may request only `ClientMetadata__AllowedScopes__N` and `offline_access`, everything else gives `invalid_scope`. `openid` has to be listed too. The list is read from the configuration on every request and not stored with the client. `sharpid.*` names stop startup in this list. [Resource indicators](#resource-indicators) apply unchanged.
- A code or refresh token whose grant contains a scope that is no longer listed gives `invalid_grant`, so the client signs the user in again. The whole grant counts, also when a refresh names only listed scopes, since the `id_token` and `aud` follow the grant. The check runs before anything is redeemed and revokes nothing, so the refresh token works again when the scope returns to the list.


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
- `.resx` localization in English and Turkish through one shared `UiText` resource, covering the views, the form errors, `register.js` (through `data-*` attributes), the rate limit page and the authorization error page. The culture comes from `Accept-Language` alone, with parent cultures as fallback (`tr-TR` reads `tr`); there is no switcher, cookie or `ui_locales`. `Localization__DefaultCulture` (`en` or `tr`, default `en`) serves browsers that match neither, and any other value stops startup.
- Pages carry `lang`, `Content-Language` and `Vary: Accept-Language`.
- Errors keep their `code` and English `message`; an optional key and arguments name the UI text where several messages share a code, such as the password rules. The Admin API, its model binding messages included, and OpenID Connect `error` and `error_description` stay English, and Admin API requests run in `Localization__DefaultCulture`.
- `Branding__LogoPath` and `Branding__FaviconPath` name `.svg`, `.png`, `.webp` or `.ico` files of at most 512 KB, read at startup; a missing, unreadable or larger file stops startup with an error naming the setting. They are served at `/branding/logo` and `/branding/favicon`, 404 when unset, with `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; sandbox`, `X-Content-Type-Options: nosniff`, and an ETag of the content hash. Pages link them as `?v=<hash>`, which is cached for a year; any other URL is revalidated with `no-cache`. The logo sits above the heading with `Branding__Name` as its `alt`. There is no default logo or favicon.
- `Branding__AccentColor` and `Branding__AccentColorDark` (`#rrggbb`, the dark one defaulting to the light one) replace the accent of the light and dark color schemes. An accent with a contrast below 4.5:1 against its page background (`#ffffff` light, `#14171c` dark) logs a warning at startup.
- The consent page shows a stored scope's `displayName`, or its name when empty, with its `description` below; the OpenID Connect scopes take their text from `UiText`.
- For a [metadata client](#client-id-metadata-documents) it also shows the host of the `client_id` and the host of the requested redirect URI, in ASCII form, and says that the name is the client's own claim and the hosts are what to trust. When every redirect URI of the client is on a loopback host, it warns that any program on the computer could be receiving the sign-in.
- Authorization errors that cannot be redirected show one branded page for every client, with a localized text and the OAuth `error` and `error_description`, HTML-encoded. It is sent with `Cache-Control: no-store` and keeps the status: 400, and for metadata clients also 429 and 503.
- Antiforgery on every form and on the UI's JSON helpers.
- Signed-in users reach `/account/security`, linked from the home page, to turn MFA on and off and to manage recovery codes ([Multi-factor authentication](#multi-factor-authentication)). It offers no password change or profile editing.
- Login errors keep account existence hidden. Registration tells whether an email is taken ([ADR-0005](adr/0005-registration-reveals-taken-emails.md)).
- The session cookie `__Host-sharpid` is HttpOnly, Secure and SameSite=Lax, lasts for the browser session with 8 hours of sliding expiration, and holds `sub`, the user's security stamp and `amr` only; a cookie without `amr` counts as `["pwd"]`. With `Server__RequireHttps` off, the session and antiforgery cookies drop the `__Host-` prefix and the Secure flag so plain HTTP development works.

### Security stamp

- Every user has a random security stamp, stored in plain text and never cached. Setting a password, through a password reset or the Admin API's `POST .../password`, renews it, and so does turning MFA on or off, by the user or through the Admin API's reset; the hash upgrade on sign-in, a new set of recovery codes and deactivating keep it.
- Authorize and consent, which read the user anyway, end a session whose stamp no longer matches. Other pages do not check it. A cookie without a stamp is rejected, so sessions from before the stamp existed sign in once more.
- Setting a password also revokes every token issued to the user, refresh tokens included, and their ad-hoc authorizations through `IUserGrantStore`; permanent consents stay, so the next sign-in asks for no consent. It revokes after saving the new stamp, so no session holding the old one can be issued new tokens. Access tokens already issued stay valid at resource servers until they expire. Turning MFA on or off revokes no token.

## Multi-factor authentication

- MFA is optional for every user: no global or per-client requirement, no "remember this device". The Admin API cannot turn it on.
- Time-based one-time passwords per RFC 6238, written in-house behind `ITotpService` in `SharpId.Application.Abstractions.Security` and implemented in `SharpId.Infrastructure.Security`: HMAC-SHA1, 6 digits, 30-second steps, 20-byte secrets and one step of tolerance either way. `IQrCodeRenderer` draws the `otpauth://` link as an inline SVG; `QRCoder` is referenced by `SharpId.Infrastructure` only, which an architecture rule enforces.
- `User` holds the secret, encrypted (`User.TotpSecret`), and `LastTotpStep`. A code for a step at or before the last accepted one is a replay and fails.
- Recovery codes live in `UserRecoveryCodes`, one row per code with a unique hash that cascades from `Users`, and exist only while MFA is on.
- Logs name the user by ID only, at `Information`: MFA turned on or off, new recovery codes, challenge passed, wrong code and recovery code used with the number left. They never contain codes, secrets or `otpauth://` links. No email is sent.

### Enrollment and the security page

- `/account/security` is for signed-in users and shows whether MFA is on and how many recovery codes are left, with a warning at 2 or fewer. A session whose stamp no longer matches ends there, since it must not change MFA.
- Turning MFA on generates a 20-byte secret and shows its QR code and the secret in base32 groups of 4. The secret travels in a Data Protection payload in a hidden field, bound to the user ID and valid for 10 minutes; nothing is stored until the user enters a valid code, and a wrong code there counts toward nothing. Then the secret is stored with 10 new recovery codes, shown once. The link is `otpauth://totp/{Branding__Name}:{email}` with `Branding__Name` as the issuer.
- Turning MFA off and getting new recovery codes, which replace all the old ones, ask for the password and a code, which may be a recovery code; one used there is spent. A wrong password or code counts toward lockout like a wrong password at sign-in, and during a lockout these forms answer "Too many attempts. Try again later." while the session stays.
- Pages that show a secret, a QR code or recovery codes are sent with `Cache-Control: no-store`, and codes appear in that response only.
- Turning MFA on or off renews the security stamp, so the user's other sessions end, and re-signs the current session with the new stamp and its existing `amr`. Tokens are not revoked. A password reset, the Admin API's `POST .../password` and deactivating leave MFA as it is.

### Sign-in

- The order is password, email confirmation where it is required, the MFA challenge, then the session. Only a user who would otherwise get a session is challenged. `prompt=login` and `max_age` send the user through both steps.
- The password step leaves the session cookie alone and sets `__Host-sharpid-mfa`: a Data Protection payload with the user ID, the security stamp and a local `returnUrl`, valid for 5 minutes. With `Server__RequireHttps` off it drops the `__Host-` prefix and the Secure flag, like the session cookie. A missing or expired cookie, or a stamp that changed since the password, sends the user back to the login page with "Sign in again.", keeping the `returnUrl` the cookie knew
- `/account/login/mfa` has one input: exactly 6 digits are tried as an authenticator code and anything else as a recovery code, which ignores dashes, spaces and case. A wrong entry answers "Invalid code." and counts toward lockout. When the account is locked the page says "Too many attempts. Try again later." and drops the challenge cookie; the login page itself keeps the rule of [Lockout](#lockout).
- The session carries `amr`: `["pwd","otp","mfa"]` after an authenticator code and `["pwd","mfa"]` after a recovery code.

### Recovery codes

- 10 codes of 80 random bits, shown as 16 base32 characters in groups of 4 (`xxxx-xxxx-xxxx-xxxx`) and stored as unkeyed SHA-256 ([ADR-0009](adr/0009-recovery-codes-unkeyed-hash.md)). Each works once, and new codes replace the whole set.

### Concurrency

- An authenticator code at the challenge is accepted by saving the step on the user, whose `Version` token ([ADR-0008](adr/0008-user-version-concurrency-token.md)) makes a parallel second use of the same code conflict. The retry reads the user again and decides on the new state: a replayed step fails as "Invalid code.", a changed security stamp or secret ends the challenge ("Sign in again."), and a lockout that began meanwhile answers "Too many attempts. Try again later." The session carries the stamp the challenge began with, never one read afterwards.
- Every write that changes the secret or the recovery codes is one atomic save together with the code it spends, and is never retried: turning MFA on, off, new recovery codes, and a recovery code spent at the challenge. A conflict then saves nothing and spends no code. The security forms answer "The account changed while saving. Try again."; at the challenge the answer is "Invalid code." A recovery code is a row, so a parallel second use deletes no row and conflicts.
- A conflict that loses a race for a code is not counted toward lockout, since the code was right. Counting a failure and clearing the count retry as at sign-in.
- The recovery codes load only on these paths, not with every user read.

### Admin reset

- `DELETE /api/v1/users/{id}/mfa` removes the secret and the recovery codes, answers 204 also when MFA is off and 404 for an unknown user, and is logged like every Admin API write. The security stamp is renewed only when MFA was on, which ends the user's sessions, and the user signs in with the password alone afterwards.

## Personal data encryption

See [ADR-0003](adr/0003-field-encryption-and-blind-index.md).

- **Encrypted with AES-256-GCM:** email, phone, first name, last name, TOTP secret.
- **Stored as hashes only:** MFA recovery codes, password reset tokens, email confirmation tokens. User tokens use unkeyed SHA-256, since 256 random bits cannot be guessed from their hash, and recovery codes do too with 80 random bits ([ADR-0009](adr/0009-recovery-codes-unkeyed-hash.md)).
- `Encryption__MasterSecret` is the root and must be at least 32 bytes; `openssl rand -hex 32` makes a suitable value. HKDF-SHA256 derives separate encryption and blind index keys and a 4-byte key id.
- A stored value is `base64(format | key id | nonce | ciphertext | tag)`. The key id is the key version, and because it comes from the secret it stays stable across rotation.
- Each encrypted property has a fixed context such as `User.Email`. The context and the header are authenticated, so moving a ciphertext to another column or editing its header fails decryption. Contexts never change once data exists.
- A query that compares, sorts or transforms an encrypted property throws instead of silently matching ciphertext. Null checks and plain projections are allowed.
- Blind indexes use HMAC-SHA256 and allow exact-match lookup only. Writes store the index under the current key. `IUserRepository.FindByEmailAsync` and the user list's email filter compute it under every configured key and match any of them.
- EF `ValueConverter`s in Persistence call `IFieldEncryptor`, so Application and Domain see plaintext. Entity configurations mark properties with `IsEncrypted("<context>")`.
- Startup fails when the secret is missing or too short. The Swarm and Kubernetes samples supply it through a Docker or Kubernetes Secret, and the Compose sample through its `.env` file; a ConfigMap also works since it maps to the same key.

### Secret rotation

See [ADR-0010](adr/0010-secret-rotation-state-and-rolling-updates.md).

- Set the new value in `Encryption__MasterSecret` and move the old one to `Encryption__PreviousSecrets__0`; more entries are allowed. Each previous secret must be at least 32 bytes. One equal to the master secret, a repeated one, or one whose key id another configured secret derives stops startup with an error that does not repeat it.
- The configured secrets form a key ring. Writes encrypt with the master secret's key; decryption picks the key the stored key id names, and an unknown id fails. Lookups check the blind index of every configured key for as long as `PreviousSecrets` is set, whatever the job's progress, so a user found before the rotation is found during it and the duplicate email check still sees old indexes.
- A single `SecretRotations` row holds `TargetKeyId`, the lowercase hex key id the data is or is being encrypted with, a keyset cursor of `EntityType` and `LastId`, `StartedAt`, `CompletedAt`, `CoveredKeyIds` and a `Version` concurrency token. `CoveredKeyIds` lists the key ids configured when the rotation completed.
- The `secret-rotation` background job runs hourly. Without a row it creates one, completed for the current key when `PreviousSecrets` is empty and otherwise starting a scan, so upgrading and rotating at once is safe. A target that differs from the current key resets the cursor and starts the scan over, and so does a completed row that does not cover every configured previous key: swapping the secrets back before the job ran with the new one still rewrites what replicas wrote with it. A completed row for the current key that covers every configured key makes a run a one-row read, also after the old secret is removed.
- The scan walks every entity type with an encrypted property, ordered by type name: today `DataProtectionKey`, `ServerKey` and `User`. Each needs a single Guid key. Batches of 500 rows are loaded in key order after the cursor, their encrypted properties are marked modified so the value converters write them with the current key, and the blind index interceptor recomputes the indexes; one save per batch also moves the cursor. Properties marked encrypted later are covered without code changes.
- Rewritten rows keep their `UpdatedAt`, since their data did not change: the repository marks them for the timestamp interceptor, which skips them in that one save. A user's `Version` is still renewed.
- A run goes to the end under its lease. A failed run resumes from the cursor after the usual 5 minutes. Re-encrypting a user renews its `Version` like any write, so a concurrent sign-in conflicts and the batch is read again, up to 3 times. A row no configured key decrypts stops the run with a warning naming the entity type and `Id`; the cursor stays and the row is never skipped.
- The job logs the count per entity type and, once complete, that `Encryption__PreviousSecrets` can be removed. Logs contain key ids, never secrets or personal data.
- After migrations and before the server keys first load, each replica reads the row and stops with a critical error when `TargetKeyId` matches no configured secret, which means a wrong secret or one replaced without moving it to `PreviousSecrets`, or when the rotation is not complete and `PreviousSecrets` is empty. Without a row nothing is checked.
- During a rolling update, replicas still on the old configuration cannot read records that new replicas or the job wrote with the new key. Restart all replicas together to avoid that window.
- To abort, swap the values: `MasterSecret=<old>` and `PreviousSecrets__0=<new>`. The job then re-encrypts everything with the old key, also when it had not yet run with the new one.

## Database

- `Database__Provider` selects the provider. Each has its own migrations project.
- `Database__AutoMigrate` defaults to on and runs migrations at startup. Failed attempts retry for about 25 seconds, so replicas can race to create a missing database and the server can still be starting.
- On SQL Server, several replicas creating a missing database together can take about a minute, because EF Core's `ALTER DATABASE` waits for the other connections and then times out before the retry succeeds. Later starts are not affected.
- A malformed connection string stops startup with an error that does not repeat its contents.

## Cache

- `ICacheService` in `SharpId.Application.Abstractions.Caching`, implemented in `SharpId.Infrastructure.Caching` over `IDistributedCache` rather than `HybridCache` ([ADR-0006](adr/0006-cache-only-sharpids-client-reads.md)). Only that namespace reaches the distributed cache.
- `Cache__Provider=Memory|Redis`, default `Memory`. `Cache__ConnectionString` is required for Redis, `Cache__InstanceName` prefixes Redis keys and defaults to `sharpid:`, and `Cache__EntryLifetime` defaults to 5 minutes, from 10 seconds to 1 hour. Startup fails on invalid values, and a malformed connection string stops startup with an error that does not repeat its contents.
- The cache holds the clients the authorize endpoint reads through `IClientDirectory` and the scopes the consent page reads through `IScopeDirectory`. Decorators in Infrastructure cache those reads and remove the entry after every write through `IClientRegistry` or `IScopeRegistry`, bootstrap included. Admin API reads through the registries, unknown clients and scopes, and OpenIddict's stores keep reading the database on every request. So do the freshness and the redirect URIs of [metadata clients](#client-id-metadata-documents), whose cached entry is removed when a fetch changes them.
- Keys are `{InstanceName}v1:client:{clientId}` and `{InstanceName}v1:scope:{name}` with System.Text.Json values. The version changes with a cached shape, so replicas of different versions never read each other's entries. An unreadable entry counts as a miss.
- Entries expire after `Cache__EntryLifetime`. With `Memory` and several replicas, another replica can serve a changed client's display name and consent type, or a changed scope's display name and description, for up to that long, while OpenIddict still checks the client, its redirect URIs and permissions against the database. With either provider, a read that began before a write can store the old client after the write removed it, which then lives out its lifetime.
- A failing cache never fails a request: reads fall back to the database and failures are logged as warnings. `/health/ready` ignores the cache. Redis connects with `abortConnect=false`, `asyncTimeout=500` and a fail-fast backlog, so the server starts and answers while Redis is down; the same keys in the connection string win. Only the first connection attempt waits, for the connect timeout of 5 seconds by default; afterwards commands fail at once while Redis stays away.
- Personal data, secrets and their hashes, tokens and security state such as token revocation and lockout counters never enter the cache, so its values are not encrypted.

## Keys

- Signing, encryption and Data Protection keys are generated on first start, encrypted with the master secret, stored in the database and rotated periodically ([ADR-0004](adr/0004-keys-in-database.md)).
- Signing uses RSA-2048 with RS256 and encryption uses AES-256. Each replica reads the server keys at start and again every hour; until the first read every request except `/health/*` returns 503, and a failed later read keeps the keys in memory.
- Signing and encryption keys are renewed every 90 days. A new signing key appears in JWKS 2 days before it signs, so resource servers caching JWKS learn it first; a new encryption key and the first keys are used at once. Which key is in use follows from the keys' creation times.
- A retired key is deleted once its successor has been in use for `Tokens__RefreshTokenLifetime` plus a day, since refresh tokens and codes are signed and encrypted with it. Shortening the lifetime therefore invalidates older refresh tokens sooner.
- When no key is fit for use, for example after a long stop, a new one is created and used at once.
- Data Protection rotates its own keys every 90 days through the database key store.
- A mounted certificate can replace the signing key: `Keys__SigningCertificates__N__CertificatePath` and `__KeyPath` (PEM), or `__PfxPath` and `__PfxPassword`. Entry 0 signs and the others are published in JWKS for verification, so operators roll certificates over through the list: add the new certificate as a further entry, which publishes it without signing, and restart; wait 2 days, as the database keys do, so resource servers caching JWKS learn it; then make it entry 0 with the old one after it and restart; and remove the old one once the last token it signed has expired. Codes and refresh tokens are signed too, so that takes `Tokens__RefreshTokenLifetime` from the second restart. The order is documented, not enforced. Certificates are read at startup only, and a missing, unreadable, non-RSA, shorter than 2048 bits or expired one stops startup.
- With a certificate, encryption keys stay in the database and keep rotating, while database signing keys are neither used, published nor rotated. Switching between a certificate and database signing keys therefore invalidates tokens signed with the previous one.

## Background jobs

`BackgroundService`s, with a database lease so one replica runs a job at a time. Jobs: token pruning, key rotation, secret rotation, log retention.

- A `JobLeases` row per job holds `Holder`, `LockedUntil`, `NextRunAt` and a `Version` concurrency token. Each replica checks about once a minute, with jitter, and takes a due, unlocked lease; the replica that loses the race gets a concurrency conflict. A job without a row runs at once.
- The lock lasts 5 minutes and is renewed every minute while the job runs; a lost lease cancels the run. A finished run is due again after the job's interval, a failed one after 5 minutes, and a replica that stops releases its lease.
- Time comes from the application clock, and the lock length absorbs clock differences between replicas.
- Jobs start once the server keys are loaded. Failures are logged as warnings and leave `/health/ready` alone.
- Intervals are fixed: token pruning and secret rotation hourly, key rotation and log retention daily.
- Token pruning removes tokens and ad-hoc authorizations that are no longer valid and older than a day, through OpenIddict's managers, and user tokens that expired more than a day ago, in batches of 1,000 through a repository. Permanent consents stay.

## Bootstrap and Admin API

- The Admin API manages clients, scopes, users and roles under `/api/v1`. It requires an access token with `aud` `sharpid` and the `sharpid.admin` scope, checked by OpenIddict's validation against the local server. Its routes skip antiforgery, since they take bearer tokens and no cookie.
- Admin controllers live in `SharpId.Api.Controllers.Admin` and derive from `AdminControllerBase`, which carries the policy; a convention puts their routes under `/api/v1`. An architecture rule enforces the base class, and the 404 gate recognises admin endpoints by their controller.
- Every write is logged at `Information` with the caller's `client_id`, the operation and the target's ID.

### Bootstrap

- A bootstrap service runs after migrations and before the server keys load, so `/health/ready` waits for it. Every declaration is checked before anything is written. A unique constraint violation or concurrency conflict from a replica bootstrapping at the same time counts as already present, so a conflict reruns the bootstrap once; any other failure stops startup.
- `Bootstrap__AdminClientSecret` creates the `sharpid-admin` Client Credentials client when missing and resets its secret when it differs, so changing the setting rotates the secret. Without it the `/api/v1` routes return 404, everything else runs and an existing `sharpid-admin` client stays. A replica that restarts with the old secret during a rolling deploy writes it back, so finish the deploy before relying on the new one.
- `Bootstrap__Clients__N__...` declares clients with the Admin API's client fields plus `ClientSecret`. `Bootstrap__Scopes__N__Name`, `__DisplayName`, `__Description`, `__Resources__N` and `__UserOnly` declare scopes. Both are created when missing and left untouched when present, which is logged. An invalid declaration stops startup, with one exception: a declared client that already exists does not stop it when only its [user-only scopes](#scopes) break the rules, since an admin may set `userOnly` at any time. A warning names the client and the scopes instead.
- Configured secrets are at least 32 characters.

### Reserved names

- `sharpid.admin` is built in like the OpenID Connect scopes, has the resource `sharpid`, is granted only to `sharpid-admin` and is rejected with `invalid_scope` in the Authorization Code flow. The Admin API cannot grant it to another client, nor change or delete it or `sharpid-admin`.
- Scope names starting with `sharpid.`, the resource `sharpid` and the client ID `sharpid-admin` are reserved.

### Clients

- A client has `clientId`, `displayName`, `type` (`Public` or `Confidential`), `consentType`, `grantTypes` (`authorization_code`, `refresh_token`, `client_credentials`), `scopes`, `redirectUris` and `postLogoutRedirectUris`. The server maps them to OpenIddict permissions and requires PKCE with `authorization_code`.
- `clientId` matches `^[a-z0-9][a-z0-9._-]{0,99}$`, which no metadata URL does. `clientId` and `type` never change after creation.
- The server generates a 32-byte secret for a confidential client and returns it once: at creation, and from `POST /api/v1/clients/{id}/secret`, which rotates it.
- `client_credentials` needs a confidential client, and a public client has no secret. `authorization_code` needs a redirect URI, and `refresh_token` needs `authorization_code`. A client with `client_credentials` alone cannot have `openid`, `email`, `profile`, `phone`, `offline_access` or a user-only scope; for a declared client a scope declared in the same configuration counts, unless it is already stored, since the stored one stays as it is. Every scope must exist.
- Redirect and post-logout URIs are absolute, have no fragment, and use `https`, `http` on a loopback host (`localhost`, `127.0.0.1`, `[::1]`) or a private-use scheme containing a dot (RFC 8252). Other `http` URIs need `Server__RequireHttps` off.
- Endpoints: list, get, create, `PUT` as a full replacement, and delete. Deleting a client deletes its authorizations and tokens.
- [Metadata clients](#client-id-metadata-documents) are listed with `metadataClient: true` and without scopes. Get and delete take the URL percent-encoded as one segment (`https:%2F%2Fclient.example.com%2Foauth%2Fclient`), while `PUT` and the secret endpoint answer 409 with `client.metadata_client`. The Admin API and the bootstrap cannot create one, and a deleted one is stored again at its next sign-in, so removing its host is what blocks it.

### Scopes

- A scope has `name`, `displayName`, `description`, `resources` and `userOnly`. Names match `^[a-z0-9][a-z0-9._:-]{0,99}$`.
- A resource is a name of the same shape, or an absolute `https` URL of at most 500 characters without a fragment or whitespace, such as `https://mcp.example.com/mcp`. `http` is allowed on a loopback host only, and only with `Server__RequireHttps` off. A URL is stored exactly as given, without normalizing it.
- `userOnly` (default `false`) marks a scope only a user can grant: Client Credentials requests for it fail with `invalid_scope`, and a client with `client_credentials` alone cannot have it. It lives in the `Properties` of OpenIddict's scope and is never read from the cache. Setting it on a scope such a client already has does not change the client, whose requests for the scope then fail.
- The list includes the built-in `openid`, `email`, `profile`, `phone`, `offline_access` and `sharpid.admin`, marked `builtIn`, which cannot change. All of them are `userOnly` except `sharpid.admin`, which only Client Credentials grant.
- Deleting a scope a client uses returns 409 with those clients' IDs. Metadata clients do not count, since their scopes come from the configuration.

### Users and roles

- A user is created active with email, an optional password, first name, last name and phone, also while registration is off; no email is sent until an admin asks for one. Without a password the stored hash is null, and signing in fails the same way as for an unknown email. Passwords follow the registration rules.
- First and last names are trimmed, at most 100 characters and free of control characters; phone numbers use E.164 (`+905551234567`). Blank values are stored as null.
- `PUT /api/v1/users/{id}` replaces email, first name, last name and phone, so a left-out value clears it. An email another user holds answers 409. New users and changed emails are always unconfirmed, and the Admin API cannot mark an email confirmed; an email that differs only in case keeps its confirmation.
- `POST .../password` sets a password, `.../unlock` lifts a lockout ([Lockout](#lockout)), and `.../activate` and `.../deactivate` toggle the user. No call removes a password or forces a change at the next sign-in. Setting a password ends the user's sessions and revokes their tokens ([Security stamp](#security-stamp)). Deactivating revokes none, since exchanges and `userinfo` already reject inactive users, but it voids every link sent to the user. Changing the email to a different address voids them too.
- `POST .../send-confirmation` and `.../send-password-reset` send a new link at once, without the cooldown, and answer 204. They answer 404 for an unknown user, then 409 with `user.inactive` for an inactive user, then 409 with `Email__Provider=None` or, for the confirmation, an email already confirmed; a 409 issues no token and sends nothing. For a user without a password the reset link works as an invitation.
- Delete removes the user's authorizations and tokens first and then the user, so a failure leaves no orphaned consent and a retry is safe.
- A user reads as `id`, `email`, `emailConfirmed`, `firstName`, `lastName`, `phoneNumber`, `isActive`, `hasPassword`, `mfaEnabled`, `lockedUntil`, `createdAt` and `updatedAt`; roles are read through their own endpoint. `lockedUntil` is the end of a lockout in force at the read, and null otherwise.
- Users are listed in `Id` order and filtered by exact email through the blind index (`?email=`) and by role (`?role=`); the filters combine, and an unknown role gives an empty list.
- A role reads as `name`, `description`, `createdAt` and `updatedAt`. Its `name` is unique and matches `^[a-z0-9][a-z0-9._:-]{0,63}$`, so a lookup with any other name finds nothing on every provider, and the `description` has at most 1000 characters. The name never changes. Role names are not personal data and are stored in plain text. Users hold roles through a `UserRoles` table, without a limit per user; many roles make access tokens larger.
- Deleting a role removes it from every user; access tokens already issued keep it until they expire.
- Endpoints: `/api/v1/roles` (list by name, get, create, `PUT` of the description, delete), `GET /api/v1/users/{id}/roles` (every role by name, unpaged), and `PUT` and `DELETE` on `/api/v1/users/{id}/roles/{roleName}`, which answer 204 whether or not the user already had the role and 404 for an unknown user or role. Users also have `POST /api/v1/users/{id}/send-confirmation` and `.../send-password-reset`, and `POST /api/v1/users/{id}/unlock`, which answers 204, or 404 for an unknown user. `DELETE /api/v1/users/{id}/mfa` removes the authenticator and the recovery codes ([Multi-factor authentication](#multi-factor-authentication)); the Admin API cannot turn MFA on.
- Roles are managed through the Admin API only; the bootstrap declares none.

### Conventions

- Lists take `offset` and `limit` (default 50, at most 200) and return `{ items, total }`.
- Failures are RFC 9457 `ProblemDetails` with an `errors` extension of `code`, `message` and `field`: 400 for validation, 404 when not found, 409 for unique or concurrency conflicts, 401 without a valid token and 403 without the scope. An unexpected error returns a generic 500 with `traceId`. Failures the framework writes, such as 401, 403 and 500, carry one `errors` entry too.
- There are no ETags, so `PUT` is last write wins.

### API docs

- `ApiDocs__Enabled` serves `/openapi/v1.json` through `Microsoft.AspNetCore.OpenApi` and Scalar at `/scalar`. It defaults to on in Development and off elsewhere, where both return 404. Scalar lists JSON APIs only and declares a bearer scheme.

## Email

- `Email__Provider=None|Smtp`, default `None`. `None` sends nothing: email confirmation is optional, password reset is off with its routes answering 404, and startup logs a warning.
- `Email__RequireConfirmation` defaults to off, and turning it on with `None` stops startup. While it is off and `Smtp` is set, registration still sends a confirmation link and signs the user in, and sign-in says nothing about confirmation.
- While it is on, a user with an unconfirmed email gets no session. Registration shows a "Check your email" page, and sign-in with the right password a "Confirm your email" page; a wrong password still answers "Invalid email or password", so the page reveals no account. Users who exist when confirmation becomes required, those the Admin API created included, see the page at their next sign-in; nothing is migrated or mailed in bulk.
- `Email__Smtp__Host`, `__Port` (587), `__Username` and `__Password` (used when a username is set) and `__Security=Auto|None|StartTls|SslOnConnect` select the server. Left out, `__Security` is `StartTls`, or `SslOnConnect` on port 465; a setting always wins. `Auto` uses STARTTLS only when the server offers it, and `None` suits local servers such as Mailpit. `Email__From__Address` is the sender, and `Email__From__Name` defaults to `Branding__Name`. `Smtp` without a host or sender stops startup.
- Confirmation links last 24 hours (`Email__ConfirmationTokenLifetime`, 1 hour to 7 days) and reset links 1 hour (`Email__PasswordResetTokenLifetime`, 5 minutes to 24 hours). Startup fails outside these ranges.

### User tokens

- A link carries a user token: 32 random bytes in base64url, stored only as its SHA-256 hash in `UserTokens`, where the hash is unique. A user holds at most one token per purpose, `EmailConfirmation` or `PasswordReset`; issuing replaces the previous one and using it removes it.
- Changing to a different email drops both tokens, since links sent to the old inbox must neither confirm nor reset anything; a change of case keeps them. Setting a password drops the reset token, and deactivating drops both.
- Links are built from `Server__Issuer` and carry only `token`: `/account/confirm-email?token=...` and `/account/reset-password?token=...`. The `GET` shows a page with a button and only the `POST` uses the token, so link scanners cannot use it up. An unknown, used, replaced or expired token and the token of an inactive user all fail with "This link is invalid or has expired."

### Flows

- The "Check your email" and "Confirm your email" pages have a button that sends the link again. With a session it names the signed-in user; without one it carries a Data Protection payload naming the user, valid for 15 minutes. It sends only to an active user whose email is unconfirmed.
- `/account/forgot-password` answers the same for every address and sends a link only to an existing, active user, one without a password included, for whom it works as an invitation. The answer takes longer for an existing user, whose token is saved, so timing can still tell accounts apart. That matters most while registration is off, since registration already tells whether an email is taken ([ADR-0005](adr/0005-registration-reveals-taken-emails.md)).
- Resending and forgot password send at most one email per user and purpose a minute. Inside the cooldown nothing is sent and the answer stays the same.
- A reset sets a new password following the registration rules and confirms the email, since the link reached the inbox. It ends the user's sessions ([Security stamp](#security-stamp)) and signs nobody in: the browser lands on the login page with a message.

### Delivery

- Emails wait in an in-process queue, a `Channel` that a `BackgroundService` reads, and MailKit sends each over a connection of its own ([ADR-0007](adr/0007-in-process-email-queue.md)). A failure is logged as a warning without a retry, and emails still queued when the process stops are lost. The queue holds 10,000 emails; when it is full a new email is dropped with a warning naming the user ID, and the request answers as usual.
- Templates are plain text and HTML with `Branding__Name` in the subject, written in Infrastructure from the `EmailText` resource in English or Turkish. The email takes the UI culture of the request that asked for it, so emails the Admin API sends use `Localization__DefaultCulture`, and an unsupported culture falls back to it. The background sender reads the texts for that culture explicitly.
- Logs name the user by ID and never contain addresses, tokens or links. A failed delivery logs the error type only, since server replies can repeat the address.

## Abuse protection

### Lockout

- Lockout is stored on the user in the database, so it holds across replicas. It cannot be turned off.
- Only a wrong password for an active user who has a password counts, and so does a wrong MFA code ([Multi-factor authentication](#multi-factor-authentication)); an unknown email, a user without a password and an inactive user never do.
- The failure window slides from the last failure: a failure more than `Lockout__FailureWindow` after the previous one starts the count again. The failure that reaches `Lockout__MaxFailedAttempts` locks the user for `Lockout__Duration`.
- Defaults: 5 attempts (3 to 20), 15 minutes of lockout (1 minute to 1 day) and a 1 hour window (1 minute to 1 day). Startup fails outside these ranges.
- During a lockout the password is not checked: sign-in spends a simulated verification, as for an unknown email, and answers "Invalid email or password." whatever the password. The login page never mentions the lockout, attempts during it are not counted, and no email is sent. The MFA challenge and the security page, which only a user who knows the password reaches, say "Too many attempts. Try again later."
- A successful sign-in, setting a password (a reset or the Admin API's `POST .../password`) and the Admin API's `POST .../unlock` clear the count. For a user with MFA a right password clears nothing, so it cannot reset the guesses at codes; passing the challenge does, and so does a successful change on the security page. An ended lockout counts as none, and the next failure starts a new count.
- `User` has a `Version` concurrency token ([ADR-0008](adr/0008-user-version-concurrency-token.md)). After a concurrency conflict, sign-in writes read the user again and retry: counting a failure up to `Lockout__MaxFailedAttempts` times, clearing the count or upgrading the hash up to 3 times. A reread that finds a lockout, an inactive user or a renewed security stamp ends the attempt. Once the retries run out the answer is "Invalid email or password." with a warning naming the user ID. Other writes keep their error path, 409 in the Admin API.
- Requests already past the lockout check when it starts are still verified, so concurrency can let a few guesses more than the limit through; the per-IP rate limit bounds that.
- A wrong password for an active user saves the count, which an unknown email does not, so timing can still tell accounts apart, as with forgot password. The per-IP rate limit slows such probing.
- The start of a lockout and attempts during one are logged at `Information` with the user ID.

### Rate limiting

- The built-in ASP.NET Core rate limiter with sliding windows of 6 segments, partitioned by client IP: `RemoteIpAddress` after the forwarded headers, with IPv6 addresses grouped by their /64 prefix. Without `Proxy__KnownNetworks` every client behind a proxy shares the proxy's address and its limit.
- Counters are per replica, which is accepted because lockout is the primary defense.
- `Account`, 20 requests a minute by default: the POSTs of login, the MFA challenge, the security page (enable, disable and new recovery codes), register, forgot password, resend confirmation, reset password and confirm email, and `/account/validate-email`, sharing one count per IP.
- `Token`, 120 requests a minute by default: `/connect/token`, counted before OpenIddict rejects a request. Hosted AI clients call it for all their users from a few shared addresses, so raise it for them: a user with 15-minute access tokens refreshes about once in 15 minutes, so 120 a minute carry roughly 1,800 concurrently active users per address.
- `ClientMetadata`, 10 a minute by default: fetches the authorize endpoint starts for [metadata clients](#client-id-metadata-documents) without a usable stored copy: unknown ones, those marked invalid and those last validated more than 24 hours ago. Requests for clients with a usable copy, refused URLs and hosts, and requests that join a running fetch never count.
- GET pages, authorize apart from those fetches, `userinfo`, end session and the Admin API are not limited.
- `RateLimiting__Enabled` defaults to on. `RateLimiting__Account__PermitLimit`, `__Account__Window`, `__Token__PermitLimit`, `__Token__Window`, `__ClientMetadata__PermitLimit` and `__ClientMetadata__Window` set the policies, from 1 to 10,000 requests and from 1 second to 1 hour. Startup fails outside these ranges.
- A rejected request gets 429 with `Retry-After` set to the policy's window, since the sliding window limiter gives no earlier time. The forms get a plain page saying "Too many attempts. Try again in a minute.", localized and branded like the other pages; `/account/validate-email` and `/connect/token` get an empty body, and the authorize endpoint shows its error page with `temporarily_unavailable`.
- Rejections are logged at `Information` with the policy and the path, or the client ID for a fetch, never the IP.

## Logging

- Serilog writes to the console and to the selected database. The structure allows more sinks later.
- Sinks: `Serilog.Sinks.Postgresql.Alternative` and `Serilog.Sinks.MSSqlServer`, chosen by `Database__Provider`.
- Default level is `Information`; `Microsoft.*`, `System.*` and `OpenIddict.*` are `Warning`, since OpenIddict logs whole requests and tokens below that. Levels are configurable.
- Data Protection's warning that keys may be stored unencrypted is dropped, since the key column is encrypted.
- `Logging__Database__Enabled` defaults to on.
- An EF migration creates the `Logs` table, and the sink's auto-create stays off to avoid races between replicas.
- `Logging__RetentionDays` defaults to 30. A daily background job deletes older rows in batches of 1,000 through a repository, also while database logging is off.
- A failing log write never affects requests; the error goes to the console.
- Logs contain user IDs only: no personal data, passwords or tokens. A `client_id` that is a URL is logged only after it passed the URL rules.

## Hosting

- HTTP on port 8080 behind a TLS-terminating proxy.
- `Server__Issuer` is required, must be a root URL without a path, and fixes discovery URLs regardless of the `Host` header.
- `Proxy__KnownNetworks` lists the CIDR ranges of proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` headers are trusted. No other address is trusted, loopback included, and without the setting no forwarded header is read.
- `Server__RequireHttps` defaults to on. Turning it off for local development logs a warning.
- Base image `aspnet:10.0-noble-chiseled-extra`, non-root and shell-less. The image is multi-arch (amd64, arm64); the SDK stage cross-compiles, so no emulation is needed. Base image patches reach users only through a new SharpId patch release.
- `/health/live` checks nothing but the process. `/health/ready` fails while the database is unreachable or has pending migrations, or the server keys are not loaded.
- `dotnet SharpId.Api.dll health ready|live` probes `http://127.0.0.1:8080/health/<check>` with a 2 second timeout before any host is built, exiting 0 when healthy, 1 otherwise and 2 for a bad argument. The image's `HEALTHCHECK` runs it on `ready` every 15 seconds, after a 60 second start period and with 4 retries ([ADR-0011](adr/0011-self-probe-health-check.md)).
- Settings are also read from files in `/run/secrets`, named after the key with `__` between sections, as Docker and Kubernetes mount secrets. Files override `appsettings*.json`; environment variables and the command line override files. The directory is fixed.
- Samples under `deploy/` for Compose (Caddy, PostgreSQL, Redis, Mailpit), Swarm (Caddy in host mode, Docker secrets, `start-first` updates) and Kubernetes (Kustomize base without a database, a kind overlay with PostgreSQL and Redis). They pin the image version. `docs/configuration.md` lists every setting and `docs/deployment.md` explains running the samples.

## Testing

- **Unit:** xUnit and NSubstitute.
- **Architecture:** NetArchTest enforces the layering rules on every build.
- **Integration:** Testcontainers with real PostgreSQL, SQL Server, Redis and Mailpit, including the end-to-end Authorization Code Flow on both databases.

## Repository

- `main`, squash merged PRs, `feature/<issue>-<short-name>` branches, Conventional Commits.
- Central Package Management, nullable enabled, warnings as errors.
- Private during development, with Apache-2.0 from the start. CI builds and tests each PR, scans for secrets, builds the amd64 image without pushing and validates the samples (`docker compose config`, `docker stack config`, and `kubectl kustomize` through `kubeconform`). The steps for going public are in `docs/public-release-checklist.md`.
- A test fails when a setting the options classes bind is missing from `docs/configuration.md`.
- A `v*` tag runs CI, then publishes amd64 and arm64 images to `ghcr.io/seckinpullu/sharpid` with an SBOM and `mode=max` provenance, and creates a GitHub Release with generated notes. `v1.2.3` is tagged `1.2.3`, `1.2`, `1` and `latest`; a pre-release such as `v1.0.0-rc.1` gets only `1.0.0-rc.1` and is marked as a pre-release. The version is built into the assemblies. Images are not signed in v1.

## Delivery slices

| # | Slice | Contents |
|---|---|---|
| 1 | Skeleton | slnx, projects, build settings, architecture tests, CI |
| 2 | Foundation | Configuration validation, provider selection, migrations, Serilog, health checks, dev Compose |
| 3 | Encryption | `IFieldEncryptor`, blind index, value converters, secret validation |
| 4 | Users | `User`, register, login, logout, Razor UI, password hasher |
| 5 | OIDC core | Authorization Code with PKCE, consent, `userinfo`, keys in database |
| 6 | Token lifecycle | Refresh rotation, Client Credentials, lease, token pruning, key rotation, mounted certificate, log retention |
| 7 | Admin API | `sharpid-admin`, declared clients and scopes, Admin API authentication, client and scope endpoints, `aud`, `ProblemDetails`, Scalar |
| 7b | Users and roles | `Role`, user and role endpoints, `role` claim |
| 8 | Cache | `ICacheService`, Memory, Redis |
| 9 | Email | SMTP, email confirmation, password reset |
| 10 | Hardening | Lockout, rate limiting |
| 10b | MFA | TOTP MFA, recovery codes |
| 11 | UI | Localization, branding |
| 12 | Secret rotation | Re-encryption, blind index and key rewrap |
| 13 | Distribution | Multi-arch image with self-probe health check, secret files, GHCR release, Compose, Swarm and Kubernetes samples, configuration and deployment docs |
| 15 | Resource indicators | `resource` (RFC 8707), URL resources, `userOnly` scopes, consent per resource, certificate rollover docs |
| 16 | Client ID metadata documents | Metadata clients fetched from allowed hosts, their consent page, fetch limit and Admin API marker, authorization error page |

Production use needs slices 9 to 12 complete.
