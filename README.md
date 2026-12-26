# SharpId

A standalone OpenID Connect server for .NET 10, shipped as a Docker image. Pull the image, set four values, and your applications get sign-in, sign-up, MFA and tokens without building their own identity system.

## What is SharpId?

SharpId is an **identity provider**: a server that signs users in and issues standard OpenID Connect and OAuth 2.0 tokens to your applications. Your web apps, SPAs, mobile apps and APIs stop handling passwords. They send users to SharpId, receive tokens back, and validate those tokens with SharpId's public keys.

It is built on [OpenIddict](https://documentation.openiddict.com) and ASP.NET Core and is meant to be run, not embedded: there is no library to reference and no code to write on the server side. You configure it with environment variables and manage it through a JSON Admin API.

**One deployment is one user pool.** A deployment holds any number of client applications that share the same users. Multi-tenancy is out of scope: run one deployment per user pool.

### Features

| Area | What you get |
|---|---|
| Protocol | Authorization Code with mandatory PKCE (`S256`), refresh token rotation with reuse detection, Client Credentials, discovery, `userinfo`, end session |
| Tokens | Signed JWT access tokens (RS256) that APIs validate offline through JWKS; `aud` from API scopes or the requested `resource` (RFC 8707), `role` from user roles |
| AI clients | MCP clients such as Claude sign users in without being registered, through client ID metadata documents from hosts you allow |
| Users | Registration, login, logout, email confirmation, password reset, account lockout, roles |
| MFA | TOTP authenticator apps (RFC 6238) with QR enrollment and one-time recovery codes; `amr` in the `id_token` |
| Login UI | Server-rendered pages in English and Turkish, with your product name, logo, favicon and accent colors |
| Admin API | JSON API under `/api/v1` for clients, scopes, users and roles, with an OpenAPI document and Scalar |
| Data | PostgreSQL or SQL Server; personal data encrypted at rest with AES-256-GCM; master secret rotation |
| Keys | Signing, encryption and Data Protection keys generated, stored encrypted in the database and rotated; optional mounted signing certificate |
| Scale | Any number of replicas on one database, an optional Redis cache, leases so background jobs run once |
| Abuse protection | Database-backed lockout and per-IP rate limiting |
| Operations | Health endpoints, structured JSON logs to the console and the database, non-root shell-less image for amd64 and arm64 |

### What is not included in v1

External logins (Google, Microsoft, ...), SMS verification, an admin UI, token introspection and revocation endpoints, CORS for browser-only clients, OpenTelemetry, a Helm chart and log sinks other than the console and the database.

### How it fits in

```mermaid
flowchart LR
    U["User's browser"] -->|"1: sign in"| S[SharpId]
    W[Web app / SPA backend] -->|"2: code + PKCE"| S
    S -->|"3: id_token, access_token, refresh_token"| W
    W -->|"4: Bearer access_token"| A[Your API]
    A -.->|"5: JWKS, cached"| S
    M[Worker / service] -->|client_credentials| S
    O[Operator] -->|Admin API| S
    S --- D[(PostgreSQL / SQL Server)]
    S --- R[(Redis, optional)]
```

---

## Table of contents

1. [What is SharpId?](#what-is-sharpid)
2. [Concepts](#concepts)
3. [Quick start](#quick-start)
4. [Installation](#installation)
   - [Requirements](#requirements)
   - [The image](#the-image)
   - [Minimum configuration](#minimum-configuration)
   - [Docker](#docker)
   - [Docker Compose](#docker-compose)
   - [Docker Swarm](#docker-swarm)
   - [Kubernetes](#kubernetes)
   - [TLS proxy and forwarded headers](#tls-proxy-and-forwarded-headers)
   - [Using SQL Server](#using-sql-server)
   - [Health checks](#health-checks)
   - [Building the image from source](#building-the-image-from-source)
5. [Configuration](#configuration)
6. [Clients and scopes](#clients-and-scopes)
   - [Connecting MCP and other AI clients](#connecting-mcp-and-other-ai-clients)
7. [Usage guide](#usage-guide)
   - [Endpoints](#endpoints)
   - [Flows](#flows)
   - [Tokens and claims](#tokens-and-claims)
   - [Walkthrough with curl](#walkthrough-with-curl)
8. [Client integration examples](#client-integration-examples)
   - [Node.js + TypeScript web app (Express)](#nodejs--typescript-web-app-express)
   - [Next.js (Auth.js)](#nextjs-authjs)
   - [React or other SPA (with a backend for frontend)](#react-or-other-spa-with-a-backend-for-frontend)
   - [Protecting a Node.js + TypeScript API](#protecting-a-nodejs--typescript-api)
   - [NestJS guard](#nestjs-guard)
   - [Service to service in TypeScript](#service-to-service-in-typescript)
   - [ASP.NET Core web app](#aspnet-core-web-app)
   - [ASP.NET Core Web API](#aspnet-core-web-api)
   - [.NET worker with Client Credentials](#net-worker-with-client-credentials)
   - [Python API (FastAPI)](#python-api-fastapi)
   - [Native and mobile apps](#native-and-mobile-apps)
9. [Example cases](#example-cases)
10. [Admin API](#admin-api)
11. [Branding and localization](#branding-and-localization)
12. [Email](#email)
13. [Security](#security)
14. [Operations](#operations)
15. [Troubleshooting](#troubleshooting)
16. [Development](#development)
17. [Further documentation](#further-documentation)
18. [License](#license)

---

## Concepts

| Term | Meaning |
|---|---|
| **Deployment** | One running SharpId installation with its own database and user pool |
| **User** | A person who signs in through SharpId |
| **Client** | An application known to SharpId that requests tokens. `Public` clients (SPAs, mobile apps) have no secret and rely on PKCE; `Confidential` clients (server-side apps, services) have a secret |
| **Metadata client** | A client nobody registered: its `client_id` is the URL of a document that describes it, fetched from a host you allow. AI clients work this way |
| **Scope** | A permission a client asks for. `openid`, `profile`, `email`, `phone` and `offline_access` are built in; you add API scopes such as `orders.read` |
| **Resource** | The audience of an API, as a name or a URL. A scope lists resources, and access tokens that grant the scope carry them in `aud`, or only the one the client asked for with `resource` |
| **Consent** | The user's approval of the scopes a client asks for. `Explicit` clients show a consent page once; `Implicit` (first-party) clients skip it |
| **Role** | A named permission a user holds, listed in access tokens under `role` |
| **Admin client** | The built-in `sharpid-admin` client, which manages a deployment through the Admin API |
| **Declared client / scope** | A client or scope listed in the `Bootstrap__...` configuration, created on start when missing and left as it is when present |
| **Master secret** | `Encryption__MasterSecret`, the root key that encrypts personal data and server keys |
| **Security stamp** | A random value per user; setting a password or turning MFA on or off renews it, which ends the user's other sessions |

The full glossary is in [GLOSSARY.md](GLOSSARY.md).

---

## Quick start

Runs SharpId behind Caddy (automatic TLS) with PostgreSQL, Redis and Mailpit on one machine, using the sample in [`deploy/compose`](deploy/compose).

1. Copy the settings file:

   ```bash
   cd deploy/compose
   cp .env.example .env
   ```

2. Generate the two required secrets and put them into `.env` as `POSTGRES_PASSWORD` and `SHARPID_MASTER_SECRET`. Also set `SHARPID_ADMIN_CLIENT_SECRET` to turn on the Admin API:

   ```bash
   openssl rand -hex 32
   ```

   **Back up the master secret now.** Losing it makes the encrypted data unrecoverable, and a database backup is useless without it.

3. Start the stack:

   ```bash
   docker compose up -d
   ```

4. Check it. With `SHARPID_HOST=localhost`, Caddy uses its internal CA, so give curl its root certificate:

   ```bash
   docker compose cp caddy:/data/caddy/pki/authorities/local/root.crt ./caddy-root.crt
   ```

   ```bash
   curl --cacert caddy-root.crt https://localhost/.well-known/openid-configuration
   ```

5. Open `https://localhost/account/register` in a browser and create a user. Emails land in Mailpit at `http://127.0.0.1:8025`.

6. Register your first application through the [Admin API](#admin-api), or declare it in `compose.yaml` with [`Bootstrap__Clients__...`](#declaring-clients-and-scopes-in-configuration), and follow one of the [client integration examples](#client-integration-examples).

Set `SHARPID_HOST` to a real domain whose DNS points at the machine, with ports 80 and 443 reachable, and Caddy gets a Let's Encrypt certificate instead.

---

## Installation

### Requirements

- A container runtime: Docker, Docker Swarm or Kubernetes.
- A database: **PostgreSQL** (the samples use 17) or **SQL Server** (the development setup uses 2022). SharpId creates its schema itself.
- A **TLS-terminating reverse proxy** in front: Caddy, Traefik, nginx, ingress-nginx, a cloud load balancer. SharpId speaks plain HTTP on port 8080.
- Optional: **Redis** 7 when you run more than one replica.
- Optional: an **SMTP server** for email confirmation and password reset.

### The image

```text
ghcr.io/seckinpullu/sharpid:<version>
```

- Platforms: `linux/amd64` and `linux/arm64`.
- Tags: a release `v1.2.3` publishes `1.2.3`, `1.2`, `1` and `latest`; a pre-release publishes only its own version. **Pin a full version** such as `1.0.0` and never use `latest`, so an upgrade is always a deliberate change.
- Base: `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra`. Non-root (UID 1654), no shell, no package manager.
- Port: HTTP `8080`.
- Built-in `HEALTHCHECK` on `/health/ready`, run by the server itself since the image has no curl ([ADR-0011](docs/adr/0011-self-probe-health-check.md)).

While the package is private, log in to GHCR with a personal access token that has `read:packages`:

```bash
echo "$GHCR_TOKEN" | docker login ghcr.io -u <github-user> --password-stdin
```

### Minimum configuration

Four settings are required; startup stops with an error naming the setting when one is missing or invalid.

```text
Database__Provider=PostgreSql
Database__ConnectionString=Host=db;Port=5432;Database=sharpid;Username=sharpid;Password=...
Encryption__MasterSecret=<openssl rand -hex 32>
Server__Issuer=https://auth.example.com
```

Behind a proxy, which is every production setup, a fifth one is required too:

```text
Proxy__KnownNetworks__0=<the network the proxy connects from, such as 172.29.0.0/24>
```

Without it, SharpId sees every request as plain HTTP from the proxy's address: OpenID Connect endpoints refuse the requests and all clients share one rate limit. See [TLS proxy and forwarded headers](#tls-proxy-and-forwarded-headers).

`Server__Issuer` is the public root URL of the server, without a path. It must use `https` unless `Server__RequireHttps=false`, which is meant for local development only.

### Docker

A single container against a database you already run. Put the proxy in front of port 8080.

```bash
docker network create sharpid
```

```bash
docker run -d --name sharpid --network sharpid --restart unless-stopped \
  -e Database__Provider=PostgreSql \
  -e Database__ConnectionString="Host=postgres;Port=5432;Database=sharpid;Username=sharpid;Password=change-me" \
  -e Encryption__MasterSecret="$(cat master_secret)" \
  -e Server__Issuer=https://auth.example.com \
  -e Proxy__KnownNetworks__0=172.18.0.0/16 \
  -e Bootstrap__AdminClientSecret="$(cat admin_client_secret)" \
  ghcr.io/seckinpullu/sharpid:1.0.0
```

Find the network's subnet for `Proxy__KnownNetworks__0` with `docker network inspect sharpid -f '{{(index .IPAM.Config 0).Subnet}}'`.

Secrets do not have to be environment variables. SharpId reads every file in `/run/secrets` as one setting, the file name being the key:

```bash
docker run -d --name sharpid --network sharpid \
  -v "$PWD/secrets:/run/secrets:ro" \
  -e Database__Provider=PostgreSql \
  -e Server__Issuer=https://auth.example.com \
  -e Proxy__KnownNetworks__0=172.18.0.0/16 \
  ghcr.io/seckinpullu/sharpid:1.0.0
```

```text
secrets/
  Encryption__MasterSecret        # one value per file; a trailing newline is dropped
  Database__ConnectionString
  Bootstrap__AdminClientSecret
```

#### Trying it locally without TLS

For a quick look on your own machine only, turn HTTPS off and use an `http://localhost` issuer:

```bash
docker run -d --name sharpid-try -p 8080:8080 \
  -e Database__Provider=PostgreSql \
  -e Database__ConnectionString="Host=host.docker.internal;Port=5432;Database=sharpid;Username=sharpid;Password=sharpid_dev" \
  -e Encryption__MasterSecret=local-only-master-secret-of-32-bytes-or-more \
  -e Server__Issuer=http://localhost:8080 \
  -e Server__RequireHttps=false \
  -e ApiDocs__Enabled=true \
  ghcr.io/seckinpullu/sharpid:1.0.0
```

The repository's [`docker-compose.dev.yml`](docker-compose.dev.yml) does the same with PostgreSQL, Redis, Mailpit and a set of test clients; [docs/manual-testing.md](docs/manual-testing.md) walks through every feature with it.

### Docker Compose

[`deploy/compose`](deploy/compose) is a single-host production setup: Caddy with automatic certificates, SharpId, PostgreSQL 17, Redis 7 and an optional Mailpit. The [Quick start](#quick-start) uses it.

| File | Purpose |
|---|---|
| `compose.yaml` | The stack. SharpId's health check gates Caddy's start |
| `Caddyfile` | `reverse_proxy sharpid:8080` for `SHARPID_HOST` |
| `.env.example` | Every variable, with comments. Copy to `.env`, which must never be committed |

Key variables in `.env`:

| Variable | Description |
|---|---|
| `SHARPID_VERSION` | The image version to run, such as `1.0.0` |
| `SHARPID_HOST` | The public host name; `localhost` uses Caddy's internal CA |
| `SHARPID_SUBNET` | The fixed subnet of the Compose network, also trusted as `Proxy__KnownNetworks__0` |
| `POSTGRES_PASSWORD`, `SHARPID_MASTER_SECRET` | Required secrets; `openssl rand -hex 32` |
| `SHARPID_ADMIN_CLIENT_SECRET` | Turns on the Admin API; empty keeps it off |
| `COMPOSE_PROFILES=mailpit` | Starts Mailpit; remove it for real email |
| `SHARPID_EMAIL_FROM`, `SMTP_*` | The sender and the SMTP server |

To add settings, such as branding or declared clients, add them to the `environment` of the `sharpid` service, or put them in a `compose.override.yaml` next to `compose.yaml`:

```yaml
services:
  sharpid:
    environment:
      Branding__Name: Acme ID
      Branding__AccentColor: "#b0004a"
      Registration__Enabled: "false"
```

Upgrade by changing `SHARPID_VERSION` and running `docker compose up -d`. Back up with:

```bash
docker compose exec postgres pg_dump -U sharpid sharpid > sharpid.sql
```

### Docker Swarm

[`deploy/swarm`](deploy/swarm) runs 2 SharpId replicas behind Caddy, with PostgreSQL and Redis, on a multi-node Swarm.

- Secrets are Docker secrets mounted in `/run/secrets` under their setting's key, so none is an environment variable.
- Caddy publishes ports in **host mode**, since the routing mesh would replace client addresses that rate limiting depends on.
- Updates run one replica at a time, start the new one first, wait for `/health/ready` and roll back on failure.
- The overlay network is encrypted (IPsec), since traffic between nodes carries tokens and passwords.

1. Label the node your DNS points at for Caddy, and the database node:

   ```bash
   docker node update --label-add sharpid.caddy=true <node>
   ```

   ```bash
   docker node update --label-add sharpid.postgres=true <node>
   ```

2. Create the settings and the secret files, as [`deploy/swarm/secrets/README.md`](deploy/swarm/secrets/README.md) shows:

   ```bash
   cd deploy/swarm && cp .env.example .env
   ```

   ```bash
   cd secrets
   openssl rand -hex 32 > master_secret
   openssl rand -hex 32 > postgres_password
   printf 'Host=postgres;Port=5432;Database=sharpid;Username=sharpid;Password=%s' "$(cat postgres_password)" > database_connection_string
   openssl rand -hex 32 > admin_client_secret
   printf '%s' 'your-smtp-password' > smtp_password
   ```

3. Deploy from `deploy/swarm`:

   ```bash
   set -a && . ./.env && set +a
   docker stack deploy --with-registry-auth -c stack.yaml sharpid-swarm
   ```

4. Check:

   ```bash
   docker service ps sharpid-swarm_sharpid
   ```

Swarm secrets and configs cannot change in place: to rotate one, add it under a new name, point the service at it and deploy again.

### Kubernetes

[`deploy/kubernetes`](deploy/kubernetes) is a Kustomize setup:

| Path | Contents |
|---|---|
| `base/` | Namespace `sharpid`, a Deployment with 2 replicas, a Service, an Ingress for ingress-nginx, a PodDisruptionBudget, a ConfigMap from `config.properties` and a Secret from `secret.env`. Bring your own database |
| `overlays/kind/` | Adds a single-replica PostgreSQL and Redis for a local [kind](https://kind.sigs.k8s.io) cluster. Not for production |

The pods run as non-root with a read-only root file system, an `emptyDir` on `/tmp`, no capabilities, the `RuntimeDefault` seccomp profile and no service account token. Probes: startup and readiness on `/health/ready` (up to 5 minutes for the first migration), liveness on `/health/live`, and a 5-second `preStop` sleep so a stopping pod drains before the ingress drops it.

Run from the repository root:

1. Create the secret settings, which are git-ignored:

   ```bash
   cp deploy/kubernetes/base/secret.env.example deploy/kubernetes/base/secret.env
   ```

   ```dotenv
   Database__ConnectionString=Host=postgres.example.com;Port=5432;Database=sharpid;Username=sharpid;Password=...
   Encryption__MasterSecret=<openssl rand -hex 32>
   Bootstrap__AdminClientSecret=<openssl rand -hex 32>
   ```

2. Edit `deploy/kubernetes/base/config.properties`, the non-secret settings:

   ```properties
   Server__Issuer=https://auth.example.com
   Proxy__KnownNetworks__0=10.244.0.0/16
   Database__Provider=PostgreSql
   Cache__Provider=Redis
   Cache__ConnectionString=redis.example.com:6379
   Email__Provider=Smtp
   Email__From__Address=no-reply@example.com
   Email__Smtp__Host=smtp.example.com
   ```

   Put the SMTP password into `secret.env` as `Email__Smtp__Password`. Change the host in `base/ingress.yaml` to match `Server__Issuer`.

3. Set `Proxy__KnownNetworks__0` to the pod CIDR the ingress controller connects from:

   ```bash
   kubectl get pods -n ingress-nginx -o wide
   ```

   ```bash
   kubectl get nodes -o jsonpath='{.items[*].spec.podCIDR}'
   ```

   A pod CIDR trusts every pod in the cluster. Add a NetworkPolicy so only the ingress controller's namespace reaches the SharpId pods on port 8080:

   ```yaml
   apiVersion: networking.k8s.io/v1
   kind: NetworkPolicy
   metadata:
     name: sharpid-from-ingress
     namespace: sharpid
   spec:
     podSelector:
       matchLabels:
         app.kubernetes.io/name: sharpid
     policyTypes: [Ingress]
     ingress:
       - from:
           - namespaceSelector:
               matchLabels:
                 kubernetes.io/metadata.name: ingress-nginx
         ports:
           - port: 8080
   ```

4. Render, apply and wait:

   ```bash
   kubectl kustomize deploy/kubernetes/base
   ```

   ```bash
   kubectl apply -k deploy/kubernetes/base
   ```

   ```bash
   kubectl -n sharpid rollout status deployment/sharpid
   ```

5. TLS: uncomment the cert-manager annotation in `ingress.yaml`, or create the secret yourself:

   ```bash
   kubectl create secret tls sharpid-tls -n sharpid --cert=tls.crt --key=tls.key
   ```

Upgrade by changing `newTag` in `base/kustomization.yaml` and applying again. Changing `config.properties` or `secret.env` also rolls the pods, since the generated names carry a content hash. For a private image, create a pull secret and uncomment `imagePullSecrets` in `deployment.yaml`:

```bash
kubectl create secret docker-registry ghcr -n sharpid \
  --docker-server=ghcr.io --docker-username=<github-user> --docker-password="$GHCR_TOKEN"
```

To keep secrets out of environment variables, mount the Secret as a volume at `/run/secrets` instead of `envFrom.secretRef`; each key becomes a file SharpId reads:

```yaml
          volumeMounts:
            - name: secrets
              mountPath: /run/secrets
              readOnly: true
      volumes:
        - name: secrets
          secret:
            secretName: sharpid-secrets
```

Branding files and a signing certificate mount the same way, from a ConfigMap or Secret, at the paths you set in `Branding__LogoPath` or `Keys__SigningCertificates__0__...`.

#### Trying it on kind

The [kind steps in docs/deployment.md](docs/deployment.md#trying-it-on-kind) create a cluster with ingress-nginx, load the image, apply `overlays/kind`, add a self-signed certificate and check the result with `dev/oidc.py --issuer https://auth.example.com --ca-file tls.crt discovery`.

### TLS proxy and forwarded headers

`Server__RequireHttps` is on by default: SharpId accepts only requests it sees as HTTPS and issues `__Host-` cookies with the `Secure` flag. Behind a TLS-terminating proxy it learns the original scheme and client IP from `X-Forwarded-Proto` and `X-Forwarded-For`, and it reads them **only** from addresses in `Proxy__KnownNetworks__N` (loopback included). Use the narrowest range that contains the proxy, and make sure the proxy overwrites `X-Forwarded-For` rather than appending to a client-supplied value, or that only the proxy can reach port 8080.

`Server__Issuer` fixes the host name in discovery and email links, so the `Host` header the proxy sends does not matter.

**Caddy** sets the headers by default:

```caddyfile
auth.example.com {
	reverse_proxy sharpid:8080
}
```

**nginx**:

```nginx
server {
    listen 443 ssl;
    http2 on;
    server_name auth.example.com;

    ssl_certificate     /etc/nginx/certs/fullchain.pem;
    ssl_certificate_key /etc/nginx/certs/privkey.pem;

    location / {
        proxy_pass http://sharpid:8080;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $remote_addr;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
```

**Traefik** (Docker labels):

```yaml
services:
  sharpid:
    labels:
      traefik.enable: "true"
      traefik.http.routers.sharpid.rule: Host(`auth.example.com`)
      traefik.http.routers.sharpid.entrypoints: websecure
      traefik.http.routers.sharpid.tls.certresolver: letsencrypt
      traefik.http.services.sharpid.loadbalancer.server.port: "8080"
```

### Using SQL Server

Set the provider and an ADO.NET connection string; migrations for SQL Server ship in the image as well.

```text
Database__Provider=SqlServer
Database__ConnectionString=Server=sql.example.com,1433;Database=sharpid;User Id=sharpid;Password=...;Encrypt=True;TrustServerCertificate=False
```

The login needs permission to create the database or the tables at the first start, while `Database__AutoMigrate` is on. When several replicas create a missing SQL Server database at the same moment, the first start can take about a minute; later starts are not affected.

### Health checks

| Endpoint | Answers 200 when |
|---|---|
| `/health/live` | The process runs |
| `/health/ready` | The database is reachable, no migration is pending and the server keys are loaded |

Until the server keys load at startup, every other request answers 503. Inside the image, the server checks itself with `dotnet SharpId.Api.dll health ready|live`, which is what the Docker `HEALTHCHECK` runs (60 seconds to start, every 15 seconds, unhealthy after 4 failures). Kubernetes ignores it and uses the probes in the sample.

### Building the image from source

```bash
docker build -t sharpid:local .
```

Multi-arch, with a version stamped into the assemblies:

```bash
docker buildx build --platform linux/amd64,linux/arm64 --build-arg VERSION=1.0.0 -t registry.example.com/sharpid:1.0.0 --push .
```

---

## Configuration

Every setting is listed with its default and allowed values in **[docs/configuration.md](docs/configuration.md)**. This section explains how settings are read and what each group is for.

### How settings are read

Keys are written in environment variable form, `Section__Key`; the same key is `Section:Key` in `appsettings.json` or on the command line. Sources, later ones winning:

1. `appsettings.json` and `appsettings.{Environment}.json`
2. Files in `/run/secrets`, one setting per file named after the key
3. Environment variables
4. Command line arguments

- **Collections** use an index starting at 0: `Proxy__KnownNetworks__0`, `Bootstrap__Clients__0__Scopes__2`.
- **Durations** are `hh:mm:ss` or `d.hh:mm:ss`: `00:15:00` is 15 minutes, `1.00:00:00` is a day.
- **Booleans** are `true` or `false`.
- An invalid, missing or out-of-range value stops startup with an error that names the setting and never repeats a secret.

### Settings by group

| Group | Keys | Purpose |
|---|---|---|
| Server | `Server__Issuer`, `Server__RequireHttps` | Public URL; HTTPS requirement |
| Proxy | `Proxy__KnownNetworks__N` | Trusted proxies for forwarded headers |
| Database | `Database__Provider`, `__ConnectionString`, `__AutoMigrate` | PostgreSQL or SQL Server; migrations at startup |
| Encryption | `Encryption__MasterSecret`, `__PreviousSecrets__N` | Root key; [secret rotation](#master-secret-rotation) |
| Cache | `Cache__Provider`, `__ConnectionString`, `__InstanceName`, `__EntryLifetime` | `Memory` or `Redis` |
| Keys | `Keys__SigningCertificates__N__...` | [Mounted signing certificate](#signing-keys-and-certificates) |
| Tokens | `Tokens__AuthorizationCodeLifetime`, `__AccessTokenLifetime`, `__RefreshTokenLifetime` | Lifetimes: 5 minutes, 15 minutes, 14 days by default |
| Bootstrap | `Bootstrap__AdminClientSecret`, `__Clients__N__...`, `__Scopes__N__...` | Admin API; [declared clients and scopes](#declaring-clients-and-scopes-in-configuration) |
| Client metadata | `ClientMetadata__Enabled`, `__AllowedHosts__N`, `__AllowedScopes__N` | [AI clients](#connecting-mcp-and-other-ai-clients) without registration, off by default |
| Registration | `Registration__Enabled` | Self-service sign-up on or off |
| Password hashing | `PasswordHashing__Iterations` | PBKDF2 iterations, 210,000 or more |
| Lockout | `Lockout__MaxFailedAttempts`, `__Duration`, `__FailureWindow` | 5 attempts, 15 minutes, 1 hour window by default |
| Rate limiting | `RateLimiting__Enabled`, `__Account__...`, `__Token__...`, `__ClientMetadata__...` | 20 and 120 requests and 10 metadata fetches a minute per IP by default |
| Email | `Email__Provider`, `__RequireConfirmation`, `__From__...`, `__Smtp__...`, token lifetimes | [Email](#email) |
| Branding | `Branding__Name`, `__LogoPath`, `__FaviconPath`, `__AccentColor`, `__AccentColorDark` | [Branding](#branding) |
| Localization | `Localization__DefaultCulture` | `en` or `tr` |
| API docs | `ApiDocs__Enabled` | OpenAPI and Scalar |
| Logging | `Logging__Database__Enabled`, `Logging__RetentionDays`, `Serilog__MinimumLevel__...` | [Logging](#logging) |

### A complete production example

```dotenv
# Required
Server__Issuer=https://auth.example.com
Database__Provider=PostgreSql
Database__ConnectionString=Host=db.internal;Port=5432;Database=sharpid;Username=sharpid;Password=...
Encryption__MasterSecret=...
Proxy__KnownNetworks__0=10.0.0.0/24

# Several replicas share a Redis cache
Cache__Provider=Redis
Cache__ConnectionString=redis.internal:6379,password=...,ssl=true

# Admin API
Bootstrap__AdminClientSecret=...

# Email with required confirmation
Email__Provider=Smtp
Email__RequireConfirmation=true
Email__From__Address=no-reply@example.com
Email__Smtp__Host=smtp.example.com
Email__Smtp__Port=587
Email__Smtp__Username=apikey
Email__Smtp__Password=...

# Look and feel
Branding__Name=Acme ID
Branding__LogoPath=/branding/logo.svg
Branding__FaviconPath=/branding/favicon.png
Branding__AccentColor=#b0004a
Branding__AccentColorDark=#ff8fb8
Localization__DefaultCulture=en

# Tokens
Tokens__AccessTokenLifetime=00:10:00
Tokens__RefreshTokenLifetime=30.00:00:00
```

---

## Clients and scopes

Every application that talks to SharpId is a **client**. You register clients either in configuration, which suits infrastructure-as-code, or through the [Admin API](#admin-api). AI clients can [connect without registration](#connecting-mcp-and-other-ai-clients).

### Client fields

| Field | Values | Notes |
|---|---|---|
| `clientId` | `^[a-z0-9][a-z0-9._-]{0,99}$` | Never changes. `sharpid-admin` is reserved |
| `displayName` | text | Shown on the consent page |
| `type` | `Public`, `Confidential` | Never changes. Confidential clients get a 32-byte secret generated by the server (Admin API) or set by you (configuration, at least 32 characters) |
| `consentType` | `Explicit` (default), `Implicit` | `Implicit` skips the consent page, for your own first-party apps |
| `grantTypes` | `authorization_code`, `refresh_token`, `client_credentials` | PKCE is always required with `authorization_code` |
| `scopes` | scope names | Every scope must exist |
| `redirectUris` | absolute URIs | Exact match. Required with `authorization_code` |
| `postLogoutRedirectUris` | absolute URIs | Where end session may return to |

Rules the server enforces:

- `client_credentials` needs a `Confidential` client; a `Public` client has no secret.
- `refresh_token` needs `authorization_code`.
- A client with `client_credentials` alone cannot have `openid`, `email`, `profile`, `phone`, `offline_access` or a [user-only scope](#scopes-and-resources).
- Redirect URIs have no fragment and use `https`, `http` on a loopback host (`localhost`, `127.0.0.1`, `[::1]`), or a private-use scheme containing a dot such as `com.example.app:/callback` (RFC 8252). Other `http` URIs need `Server__RequireHttps=false`.

### Which client type to choose

| Application | Type | Grants | Scopes |
|---|---|---|---|
| Server-rendered web app (Express, Next.js, ASP.NET Core MVC) | `Confidential` | `authorization_code`, `refresh_token` | `openid profile email offline_access` + API scopes |
| SPA with a backend for frontend | `Confidential` (the backend) | `authorization_code`, `refresh_token` | as above |
| Mobile or desktop app | `Public` | `authorization_code`, `refresh_token` | as above |
| Worker, cron job, service-to-service | `Confidential` | `client_credentials` | API scopes only |
| API (resource server) | none | | APIs only validate tokens; they need no client |

### Scopes and resources

The built-in scopes are `openid`, `profile`, `email`, `phone`, `offline_access` and `sharpid.admin`. Add a scope for each API permission, and give it the API's **resource**, which becomes `aud` in access tokens:

```json
{
  "name": "orders.read",
  "displayName": "Read your orders",
  "description": "Lets the app see your order history.",
  "resources": ["orders-api"],
  "userOnly": false
}
```

| Field | Values | Notes |
|---|---|---|
| `name` | `^[a-z0-9][a-z0-9._:-]{0,99}$` | Never changes |
| `displayName`, `description` | text | Shown on the consent page |
| `resources` | names of the same shape as `name`, or absolute `https` URLs such as `https://mcp.example.com/mcp` | URLs have at most 500 characters and no fragment, and are kept exactly as given: `https://mcp.example.com/mcp/` is another resource. `http` URLs need a loopback host and `Server__RequireHttps=false` |
| `userOnly` | `true`, `false` (default) | `true` for a permission only a user can grant. Client Credentials requests for it fail with `invalid_scope` |

Use a URL when clients name the API with the [`resource` parameter](#resource-indicators), as MCP clients do. Names starting with `sharpid.` and the resource `sharpid` are reserved. Deleting a scope a client still uses answers 409 with those clients' IDs.

### Declaring clients and scopes in configuration

`Bootstrap__...` settings create clients and scopes at startup **when they are missing** and leave them untouched when present, so later changes through the Admin API are kept. An invalid declaration stops startup. One case only logs a warning, because an admin can cause it later: a declared client with `client_credentials` alone that already exists, while one of its scopes has become `userOnly`. A client that would have to be created with such a scope still stops startup.

```yaml
services:
  sharpid:
    environment:
      # An API scope
      Bootstrap__Scopes__0__Name: orders.read
      Bootstrap__Scopes__0__DisplayName: Read your orders
      Bootstrap__Scopes__0__Resources__0: orders-api

      # A scope of an MCP server that only users can grant
      Bootstrap__Scopes__1__Name: meetings.read
      Bootstrap__Scopes__1__DisplayName: Read your meetings
      Bootstrap__Scopes__1__Resources__0: https://mcp.example.com/mcp
      Bootstrap__Scopes__1__UserOnly: "true"

      # A first-party web app
      Bootstrap__Clients__0__ClientId: shop-web
      Bootstrap__Clients__0__DisplayName: Acme Shop
      Bootstrap__Clients__0__Type: Confidential
      Bootstrap__Clients__0__ClientSecret: ${SHOP_WEB_SECRET}   # 32+ characters
      Bootstrap__Clients__0__ConsentType: Implicit
      Bootstrap__Clients__0__GrantTypes__0: authorization_code
      Bootstrap__Clients__0__GrantTypes__1: refresh_token
      Bootstrap__Clients__0__Scopes__0: openid
      Bootstrap__Clients__0__Scopes__1: profile
      Bootstrap__Clients__0__Scopes__2: email
      Bootstrap__Clients__0__Scopes__3: offline_access
      Bootstrap__Clients__0__Scopes__4: orders.read
      Bootstrap__Clients__0__RedirectUris__0: https://shop.example.com/callback
      Bootstrap__Clients__0__PostLogoutRedirectUris__0: https://shop.example.com/

      # A background worker
      Bootstrap__Clients__1__ClientId: billing-worker
      Bootstrap__Clients__1__Type: Confidential
      Bootstrap__Clients__1__ClientSecret: ${BILLING_WORKER_SECRET}
      Bootstrap__Clients__1__GrantTypes__0: client_credentials
      Bootstrap__Clients__1__Scopes__0: orders.read

      # A mobile app
      Bootstrap__Clients__2__ClientId: shop-mobile
      Bootstrap__Clients__2__Type: Public
      Bootstrap__Clients__2__GrantTypes__0: authorization_code
      Bootstrap__Clients__2__GrantTypes__1: refresh_token
      Bootstrap__Clients__2__Scopes__0: openid
      Bootstrap__Clients__2__Scopes__1: offline_access
      Bootstrap__Clients__2__Scopes__2: orders.read
      Bootstrap__Clients__2__RedirectUris__0: com.example.shop:/callback
```

Generate client secrets with `openssl rand -hex 32`: hex secrets need no URL encoding in form posts or Basic authentication.

### Connecting MCP and other AI clients

An MCP server can use SharpId to sign its users in. AI clients that connect to it are not registered one by one: such a client sends an https URL as `client_id`, and SharpId reads its name and redirect URIs from the JSON document there (OAuth Client ID Metadata Document). You decide which hosts may do that and which scopes they get.

```yaml
services:
  sharpid:
    environment:
      # The MCP server's scope. Its resource is the URL users enter in their AI client
      Bootstrap__Scopes__0__Name: meetings.read
      Bootstrap__Scopes__0__DisplayName: Read your meetings
      Bootstrap__Scopes__0__Resources__0: https://mcp.example.com/mcp
      Bootstrap__Scopes__0__UserOnly: "true"

      # Clients whose client_id is a URL on claude.ai may sign users in
      ClientMetadata__Enabled: "true"
      ClientMetadata__AllowedHosts__0: claude.ai
      ClientMetadata__AllowedScopes__0: openid
      ClientMetadata__AllowedScopes__1: meetings.read

      # Hosted AI clients call from a few shared addresses
      RateLimiting__Token__PermitLimit: "1200"
```

The MCP server names `https://auth.example.com/` as its authorization server in its protected resource metadata, and accepts access tokens whose `aud` is `https://mcp.example.com/mcp`. Nothing else is needed. Known client IDs:

| Client | `client_id` | Redirect URI |
|---|---|---|
| Claude on the web and desktop | `https://claude.ai/oauth/mcp-oauth-client-metadata` | `https://claude.ai/api/mcp/auth_callback` |
| Claude Code | `https://claude.ai/oauth/claude-code-client-metadata` | a loopback address on any port |

What to know:

- **Hosts** are compared exactly, so list each subdomain. Removing a host, or turning the feature off, stops its clients with the restart, also those that signed users in before.
- **Scopes**: these clients may request only the listed scopes and `offline_access`; anything else gives `invalid_scope`. After you remove a scope, a refresh token whose grant has it gives `invalid_grant`, also when the request names other scopes, and the client signs the user in again.
- **Consent** is always asked. The page shows the host that publishes the client and the host the user is sent to, since the name is only the client's own claim. For a client that receives the sign-in on the user's computer it adds a warning.
- **Updates**: SharpId fetches the document again when its HTTP cache headers say so, after 5 minutes at the earliest and 24 hours at the latest. While the host is unreachable, a client that worked before keeps working for 24 hours after the last successful fetch. A document that is gone or invalid stops its client at once, until it is valid again.
- **Network**: SharpId fetches directly over HTTPS, without the system proxy, follows no redirects and never connects to private or other special-use addresses.

---

## Usage guide

### Endpoints

| Path | Purpose |
|---|---|
| `/.well-known/openid-configuration` | Discovery document |
| `/.well-known/jwks` | Public signing keys (JWKS) |
| `/connect/authorize` | Authorization endpoint (Authorization Code + PKCE) |
| `/connect/token` | Token endpoint (`authorization_code`, `refresh_token`, `client_credentials`) |
| `/connect/userinfo` | User claims for an access token |
| `/connect/endsession` | Ends the browser session (RP-initiated logout) |
| `/account/login`, `/account/register`, `/account/logout` | Login UI |
| `/account/forgot-password`, `/account/reset-password`, `/account/confirm-email` | Email flows, when email is configured |
| `/account/security` | MFA settings for the signed-in user |
| `/api/v1/...` | [Admin API](#admin-api) |
| `/openapi/v1.json`, `/scalar` | API docs, when `ApiDocs__Enabled=true` |
| `/branding/logo`, `/branding/favicon` | Branding files, when configured |
| `/health/live`, `/health/ready` | Health checks |

Clients authenticate at the token endpoint with `client_secret_basic` (HTTP Basic) or `client_secret_post` (form fields). Public clients send only `client_id` and rely on PKCE.

> **The issuer has a trailing slash.** For `Server__Issuer=https://auth.example.com`, discovery and the `iss` claim read `https://auth.example.com/`. Libraries that compare the issuer exactly need the trailing slash too.

### Flows

#### Authorization Code with PKCE

```mermaid
sequenceDiagram
    participant B as Browser
    participant C as Client app
    participant S as SharpId
    C->>C: create code_verifier, code_challenge = S256(code_verifier), state
    C->>B: redirect to /connect/authorize
    B->>S: GET /connect/authorize?response_type=code&client_id&redirect_uri&scope&state&code_challenge&code_challenge_method=S256
    S->>B: login page (and MFA challenge, consent page when needed)
    B->>S: credentials
    S->>B: redirect to redirect_uri?code&state
    B->>C: GET /callback?code&state
    C->>S: POST /connect/token (code, code_verifier, client authentication)
    S->>C: id_token, access_token, refresh_token (with offline_access)
```

Authorization parameters SharpId honours:

| Parameter | Notes |
|---|---|
| `response_type=code` | The only response type. Implicit and hybrid flows are disabled |
| `code_challenge`, `code_challenge_method=S256` | Required; `plain` is rejected |
| `scope` | Must include `openid` for an `id_token`; `offline_access` for a refresh token |
| `state`, `nonce` | Echoed back as usual |
| `prompt=login`, `max_age` | Forces a new sign-in, MFA included. Check `auth_time` in the `id_token`, since the user can edit the URL |
| `prompt=consent` | Shows the consent page again |
| `resource` | The URL of the one API the tokens are for; see [Resource indicators](#resource-indicators) |

#### Resource indicators

A client can say which API it wants a token for with `resource` (RFC 8707). MCP clients always send it. The access token's `aud` is then exactly that URL, whatever other resources the scopes have:

```text
/connect/authorize?...&scope=openid%20meetings.read&resource=https%3A%2F%2Fmcp.example.com%2Fmcp
```

- Every API scope in the request must list the URL in its `resources`, character by character, and there must be at least one such scope.
- The code and the refresh token stay bound to the resource. Token requests may repeat `resource` or leave it out, with the same `aud`; a different one gives `invalid_target` and leaves the code or refresh token usable.
- When the scopes no longer list the resource, exchanges fail with `invalid_target`.
- Consent is stored per resource, so a user approves each API separately.
- Client Credentials requests take `resource` under the same rules.
- Without `resource`, `aud` lists the resources of all granted scopes.

#### Refresh tokens

- Issued only for the `offline_access` scope and only to clients with the `refresh_token` grant, public clients included.
- **Every use returns a new refresh token**; store the new one. The lifetime (14 days by default) slides with every use.
- Reusing an old refresh token is rejected with `invalid_grant` and revokes every token of that authorization. Make sure two requests never refresh with the same token at once.
- Refreshing re-reads the user: a deleted or deactivated user gets `invalid_grant`, and new claims (name, email, roles) appear in the new tokens.
- Setting a password (reset or Admin API) revokes all of the user's tokens.

#### Client Credentials

For machine-to-machine calls. The access token's `sub` is the `client_id`; there is no `id_token`, no refresh token and no `role`. The [user-only scopes](#scopes-and-resources), which are `openid`, `email`, `profile`, `phone`, `offline_access` and those marked `userOnly`, are rejected with `invalid_scope`, also for a client that can sign users in as well.

#### Logout

Send the browser to `/connect/endsession` with `post_logout_redirect_uri` (registered on the client) and, ideally, `id_token_hint`. With a valid `id_token_hint` for the signed-in user, SharpId signs out without asking; otherwise it shows a confirmation page. Ending the browser session does not revoke refresh tokens; drop them in your app.

### Tokens and claims

| Claim | `id_token` | access token | `userinfo` | Notes |
|---|---|---|---|---|
| `sub` | yes | yes | yes | The user ID (a GUID), or the `client_id` for Client Credentials |
| `email`, `email_verified` | with `email` | no | with `email` | |
| `given_name`, `family_name`, `name`, `updated_at` | with `profile` | no | with `profile` | `name` only when both names are set |
| `phone_number`, `phone_number_verified` | with `phone` | no | with `phone` | Phone numbers are not verified in v1 |
| `auth_time` | yes | no | no | When the user signed in |
| `amr` | yes | no | no | `["pwd"]`, `["pwd","otp","mfa"]` with an authenticator code, `["pwd","mfa"]` with a recovery code |
| `scope` | no | yes | no | Space-separated string |
| `client_id` | no | yes | no | |
| `aud` | the client | the requested `resource`, or the resources of the granted scopes | | A string for one resource, an array for several. Left out of access tokens when no granted scope has a resource |
| `role` | no | yes | no | Always a JSON array, left out when the user has no roles |

Access tokens are signed, unencrypted JWTs with the header `typ: at+jwt` and algorithm RS256. Personal data never appears in access tokens. A decoded access token looks like this:

```json
{
  "iss": "https://auth.example.com/",
  "sub": "8c2b0d0e-5a3e-4f7a-9b8e-3c1f2d4a5b6c",
  "client_id": "shop-web",
  "scope": "openid profile email offline_access orders.read",
  "aud": "orders-api",
  "role": ["editor"],
  "iat": 1766150000,
  "nbf": 1766150000,
  "exp": 1766150900,
  "jti": "..."
}
```

Default lifetimes, all configurable: authorization code 5 minutes, access token and `id_token` 15 minutes, refresh token 14 days.

### Walkthrough with curl

Client Credentials, then a call to an API:

```bash
TOKEN=$(curl -s -u billing-worker:$BILLING_WORKER_SECRET \
  -d grant_type=client_credentials -d scope=orders.read \
  https://auth.example.com/connect/token | jq -r .access_token)
```

```bash
curl -H "Authorization: Bearer $TOKEN" https://orders.example.com/orders
```

Authorization Code by hand, for a confidential client with the redirect URI `https://shop.example.com/callback`:

```bash
VERIFIER=$(openssl rand -base64 48 | tr -d '=+/\n' | cut -c1-64)
CHALLENGE=$(printf '%s' "$VERIFIER" | openssl dgst -sha256 -binary | openssl base64 | tr '+/' '-_' | tr -d '=\n')
echo "https://auth.example.com/connect/authorize?response_type=code&client_id=shop-web&redirect_uri=https%3A%2F%2Fshop.example.com%2Fcallback&scope=openid%20profile%20email%20offline_access&state=xyz&code_challenge=$CHALLENGE&code_challenge_method=S256"
```

Open the URL, sign in, copy `code` from the redirect, then:

```bash
curl -s -u shop-web:$SHOP_WEB_SECRET \
  -d grant_type=authorization_code -d code=<code> -d code_verifier=$VERIFIER \
  -d redirect_uri=https://shop.example.com/callback \
  https://auth.example.com/connect/token
```

Refresh and read the user:

```bash
curl -s -u shop-web:$SHOP_WEB_SECRET -d grant_type=refresh_token -d refresh_token=<refresh_token> https://auth.example.com/connect/token
```

```bash
curl -s -H "Authorization: Bearer <access_token>" https://auth.example.com/connect/userinfo
```

The repository's [`dev/oidc.py`](dev/oidc.py) scripts all of this against a local development server; see [docs/manual-testing.md](docs/manual-testing.md).

---

## Client integration examples

Every example uses these values; replace them with yours.

| Value | Example |
|---|---|
| Issuer | `https://auth.example.com/` (note the trailing slash) |
| Web client | `shop-web`, confidential, redirect `https://shop.example.com/callback` |
| API resource | `orders-api`, scope `orders.read` |
| Worker client | `billing-worker`, confidential, `client_credentials` |

Any certified OpenID Connect library works with SharpId. The usual settings are: response type `code`, PKCE `S256`, the client authentication method `client_secret_basic`, and the scopes the client is registered for.

### Node.js + TypeScript web app (Express)

A server-rendered app with [`openid-client`](https://github.com/panva/openid-client) v6 and `express-session`. Register `shop-web` as a confidential client with `authorization_code` and `refresh_token`, the redirect URI `https://shop.example.com/callback` and the post-logout URI `https://shop.example.com/`.

```bash
npm install express express-session openid-client
npm install -D typescript tsx @types/express @types/express-session
```

```ts
// src/auth.ts
import * as oidc from 'openid-client';

const issuer = new URL(process.env.SHARPID_ISSUER ?? 'https://auth.example.com/');

// Discovery reads the endpoints and the issuer from /.well-known/openid-configuration.
export const config = await oidc.discovery(
  issuer,
  process.env.SHARPID_CLIENT_ID!,     // shop-web
  process.env.SHARPID_CLIENT_SECRET!, // SharpId accepts client_secret_post and client_secret_basic
  undefined,
  // For a local http://localhost:8080 issuer with Server__RequireHttps=false only:
  issuer.protocol === 'http:' ? { execute: [oidc.allowInsecureRequests] } : undefined,
);

export const redirectUri = process.env.SHARPID_REDIRECT_URI ?? 'https://shop.example.com/callback';
export const postLogoutRedirectUri = process.env.SHARPID_POST_LOGOUT_URI ?? 'https://shop.example.com/';
export const scope = 'openid profile email offline_access orders.read';
```

```ts
// src/server.ts
import express from 'express';
import session from 'express-session';
import * as oidc from 'openid-client';
import { config, redirectUri, postLogoutRedirectUri, scope } from './auth.js';

declare module 'express-session' {
  interface SessionData {
    pending?: { codeVerifier: string; state: string; returnTo: string };
    user?: { sub: string; email?: string; name?: string; amr?: string[] };
    tokens?: { accessToken: string; refreshToken?: string; idToken?: string; expiresAt: number };
  }
}

const app = express();
app.set('trust proxy', 1);
app.use(session({
  secret: process.env.SESSION_SECRET!,
  resave: false,
  saveUninitialized: false,
  cookie: { httpOnly: true, secure: true, sameSite: 'lax' },
}));

app.get('/login', async (req, res) => {
  const codeVerifier = oidc.randomPKCECodeVerifier();
  const state = oidc.randomState();
  req.session.pending = { codeVerifier, state, returnTo: String(req.query.returnTo ?? '/') };

  const url = oidc.buildAuthorizationUrl(config, {
    redirect_uri: redirectUri,
    scope,
    state,
    code_challenge: await oidc.calculatePKCECodeChallenge(codeVerifier),
    code_challenge_method: 'S256',
  });
  res.redirect(url.href);
});

app.get('/callback', async (req, res) => {
  const pending = req.session.pending;
  if (!pending) return res.redirect('/login');

  const currentUrl = new URL(req.originalUrl, `${req.protocol}://${req.get('host')}`);
  const tokens = await oidc.authorizationCodeGrant(config, currentUrl, {
    pkceCodeVerifier: pending.codeVerifier,
    expectedState: pending.state,
  });

  const claims = tokens.claims()!; // the validated id_token
  req.session.pending = undefined;
  req.session.user = {
    sub: claims.sub,
    email: claims.email as string | undefined,
    name: claims.name as string | undefined,
    amr: claims.amr as string[] | undefined,
  };
  req.session.tokens = {
    accessToken: tokens.access_token,
    refreshToken: tokens.refresh_token,
    idToken: tokens.id_token,
    expiresAt: Date.now() + (tokens.expires_in ?? 0) * 1000,
  };
  res.redirect(pending.returnTo);
});

// Returns a valid access token, refreshing it shortly before it expires.
// SharpId rotates refresh tokens, so the new one must replace the old one.
async function accessToken(req: express.Request): Promise<string> {
  const t = req.session.tokens!;
  if (Date.now() < t.expiresAt - 30_000 || !t.refreshToken) return t.accessToken;

  const refreshed = await oidc.refreshTokenGrant(config, t.refreshToken);
  req.session.tokens = {
    accessToken: refreshed.access_token,
    refreshToken: refreshed.refresh_token ?? t.refreshToken,
    idToken: refreshed.id_token ?? t.idToken,
    expiresAt: Date.now() + (refreshed.expires_in ?? 0) * 1000,
  };
  return refreshed.access_token;
}

const requireUser: express.RequestHandler = (req, res, next) =>
  req.session.user ? next() : res.redirect(`/login?returnTo=${encodeURIComponent(req.originalUrl)}`);

app.get('/', (req, res) => {
  res.send(req.session.user ? `Hello ${req.session.user.name ?? req.session.user.email}` : '<a href="/login">Sign in</a>');
});

app.get('/orders', requireUser, async (req, res) => {
  const response = await fetch('https://orders.example.com/orders', {
    headers: { Authorization: `Bearer ${await accessToken(req)}` },
  });
  res.json(await response.json());
});

app.get('/me', requireUser, async (req, res) => {
  const userInfo = await oidc.fetchUserInfo(config, await accessToken(req), req.session.user!.sub);
  res.json(userInfo);
});

app.post('/logout', (req, res) => {
  const idToken = req.session.tokens?.idToken;
  req.session.destroy(() => {
    const url = oidc.buildEndSessionUrl(config, {
      post_logout_redirect_uri: postLogoutRedirectUri,
      ...(idToken ? { id_token_hint: idToken } : {}),
    });
    res.redirect(url.href);
  });
});

app.listen(3000);
```

In production, keep sessions in a shared store (Redis, a database) rather than the memory store, and run concurrent refreshes for one session through a single request, since a reused refresh token revokes the whole authorization.

### Next.js (Auth.js)

[Auth.js](https://authjs.dev) (`next-auth` v5) with SharpId as an OIDC provider. Register `shop-web` with the redirect URI `https://shop.example.com/api/auth/callback/sharpid` and the post-logout URI `https://shop.example.com/`.

```bash
npm install next-auth@5
```

```dotenv
# .env.local
AUTH_SECRET=<npx auth secret>
AUTH_URL=https://shop.example.com
SHARPID_ISSUER=https://auth.example.com/
SHARPID_CLIENT_ID=shop-web
SHARPID_CLIENT_SECRET=...
```

```ts
// auth.ts
import NextAuth from 'next-auth';
import type { JWT } from 'next-auth/jwt';

const issuer = process.env.SHARPID_ISSUER!; // keep the trailing slash: it must equal the discovery issuer

async function refresh(token: JWT): Promise<JWT> {
  const response = await fetch(new URL('connect/token', issuer), {
    method: 'POST',
    headers: {
      'Content-Type': 'application/x-www-form-urlencoded',
      Authorization: 'Basic ' + Buffer.from(`${process.env.SHARPID_CLIENT_ID}:${process.env.SHARPID_CLIENT_SECRET}`).toString('base64'),
    },
    body: new URLSearchParams({ grant_type: 'refresh_token', refresh_token: token.refreshToken as string }),
  });
  const body = await response.json();
  if (!response.ok) return { ...token, error: 'RefreshFailed' };

  return {
    ...token,
    accessToken: body.access_token,
    refreshToken: body.refresh_token ?? token.refreshToken, // rotated on every use
    expiresAt: Math.floor(Date.now() / 1000) + body.expires_in,
  };
}

export const { handlers, auth, signIn, signOut } = NextAuth({
  providers: [
    {
      id: 'sharpid',
      name: 'SharpId',
      type: 'oidc',
      issuer,
      clientId: process.env.SHARPID_CLIENT_ID,
      clientSecret: process.env.SHARPID_CLIENT_SECRET,
      authorization: { params: { scope: 'openid profile email offline_access orders.read' } },
      checks: ['pkce', 'state'],
    },
  ],
  callbacks: {
    async jwt({ token, account }) {
      if (account) {
        return {
          ...token,
          accessToken: account.access_token,
          refreshToken: account.refresh_token,
          idToken: account.id_token,
          expiresAt: account.expires_at,
        };
      }
      if (Date.now() / 1000 < (token.expiresAt as number) - 30) return token;
      return refresh(token);
    },
    async session({ session, token }) {
      // Expose only what the browser needs; the access token stays on the server in route handlers.
      return { ...session, error: token.error as string | undefined };
    },
  },
});
```

```ts
// app/api/auth/[...nextauth]/route.ts
import { handlers } from '@/auth';
export const { GET, POST } = handlers;
```

```tsx
// app/page.tsx
import { auth, signIn, signOut } from '@/auth';

export default async function Home() {
  const session = await auth();
  if (!session) {
    return <form action={async () => { 'use server'; await signIn('sharpid'); }}><button>Sign in</button></form>;
  }
  return (
    <>
      <p>Signed in as {session.user?.email}</p>
      <form action={async () => { 'use server'; await signOut(); }}><button>Sign out</button></form>
    </>
  );
}
```

To call an API from a route handler, read the access token with `getToken` from `next-auth/jwt`, or keep it in a server-side session store. `signOut()` ends the Auth.js session only; to end the SharpId session too, redirect to `https://auth.example.com/connect/endsession?id_token_hint=<id_token>&post_logout_redirect_uri=https%3A%2F%2Fshop.example.com%2F`.

### React or other SPA (with a backend for frontend)

SharpId v1 sends **no CORS headers**, so JavaScript on another origin cannot call `/connect/token` or `/connect/userinfo`. Use the **backend for frontend** (BFF) pattern, which is also the recommended practice for browser apps: a small server on the SPA's own origin runs the code flow, keeps the tokens, and gives the SPA an HttpOnly session cookie.

```mermaid
flowchart LR
    SPA[React SPA] -->|"same-origin fetch, cookie"| BFF["BFF: Express"]
    BFF -->|"code flow, tokens"| S[SharpId]
    BFF -->|"Bearer access_token"| API[Orders API]
```

The [Express example](#nodejs--typescript-web-app-express) already is a BFF: serve the SPA's build from it and add JSON routes. On the React side:

```tsx
// src/useUser.ts
import { useEffect, useState } from 'react';

export type User = { sub: string; email?: string; name?: string };

export function useUser() {
  const [user, setUser] = useState<User | null | undefined>(undefined);
  useEffect(() => {
    fetch('/me', { credentials: 'include' })
      .then((r) => (r.ok ? r.json() : null))
      .then(setUser);
  }, []);
  return user; // undefined while loading, null when signed out
}

export const signIn = () => { window.location.href = `/login?returnTo=${encodeURIComponent(location.pathname)}`; };
export const signOut = () => {
  const form = document.createElement('form');
  form.method = 'POST';
  form.action = '/logout';
  document.body.append(form);
  form.submit();
};
```

```tsx
// src/App.tsx
import { useUser, signIn, signOut } from './useUser';

export default function App() {
  const user = useUser();
  if (user === undefined) return <p>Loading…</p>;
  if (user === null) return <button onClick={signIn}>Sign in</button>;
  return (
    <>
      <p>Hello {user.name ?? user.email}</p>
      <button onClick={signOut}>Sign out</button>
    </>
  );
}
```

In the BFF, protect state-changing JSON routes against CSRF (for example by requiring a custom header such as `X-Requested-With`, which cross-site forms cannot send) and proxy API calls through it with the user's access token. Change the `/me` route to answer 401 instead of redirecting when there is no session.

### Protecting a Node.js + TypeScript API

An API only validates access tokens: it needs no client registration, only the issuer and its own resource name. With [`jose`](https://github.com/panva/jose) and Express:

```bash
npm install express jose
```

```ts
// src/auth.ts
import type { RequestHandler } from 'express';
import { createRemoteJWKSet, jwtVerify, type JWTPayload } from 'jose';

const issuer = process.env.SHARPID_ISSUER ?? 'https://auth.example.com/';
const audience = process.env.API_RESOURCE ?? 'orders-api';

// Fetched once and cached; unknown key IDs trigger a refetch, so key rotation needs no restart.
const jwks = createRemoteJWKSet(new URL('.well-known/jwks', issuer));

export type AccessToken = JWTPayload & { scope?: string; client_id?: string; role?: string[] };

declare global {
  namespace Express {
    interface Request { token?: AccessToken }
  }
}

export const authenticate: RequestHandler = async (req, res, next) => {
  const header = req.headers.authorization;
  if (!header?.startsWith('Bearer ')) return res.status(401).set('WWW-Authenticate', 'Bearer').end();

  try {
    const { payload } = await jwtVerify<AccessToken>(header.slice(7), jwks, {
      issuer,
      audience,
      algorithms: ['RS256'],
      typ: 'at+jwt',
    });
    req.token = payload;
    next();
  } catch {
    res.status(401).set('WWW-Authenticate', 'Bearer error="invalid_token"').end();
  }
};

export const requireScope = (scope: string): RequestHandler => (req, res, next) =>
  req.token?.scope?.split(' ').includes(scope) ? next() : res.status(403).end();

export const requireRole = (role: string): RequestHandler => (req, res, next) =>
  req.token?.role?.includes(role) ? next() : res.status(403).end();
```

```ts
// src/server.ts
import express from 'express';
import { authenticate, requireScope, requireRole } from './auth.js';

const app = express();

app.get('/orders', authenticate, requireScope('orders.read'), (req, res) => {
  // sub is the user ID, or the client ID for Client Credentials tokens.
  res.json({ owner: req.token!.sub, orders: [] });
});

app.delete('/orders/:id', authenticate, requireScope('orders.read'), requireRole('admin'), (req, res) => {
  res.status(204).end();
});

app.listen(4000);
```

A token for a user carries `client_id` and a GUID `sub`; a Client Credentials token has `sub` equal to `client_id`. Use that to tell users from services when it matters.

### NestJS guard

The same validation as a NestJS guard:

```ts
// auth.guard.ts
import { CanActivate, ExecutionContext, Injectable, SetMetadata, UnauthorizedException, ForbiddenException } from '@nestjs/common';
import { Reflector } from '@nestjs/core';
import { createRemoteJWKSet, jwtVerify } from 'jose';

const issuer = process.env.SHARPID_ISSUER ?? 'https://auth.example.com/';
const jwks = createRemoteJWKSet(new URL('.well-known/jwks', issuer));

export const Scopes = (...scopes: string[]) => SetMetadata('scopes', scopes);

@Injectable()
export class SharpIdGuard implements CanActivate {
  constructor(private readonly reflector: Reflector) {}

  async canActivate(context: ExecutionContext): Promise<boolean> {
    const request = context.switchToHttp().getRequest();
    const token = request.headers.authorization?.replace(/^Bearer /, '');
    if (!token) throw new UnauthorizedException();

    const { payload } = await jwtVerify(token, jwks, { issuer, audience: 'orders-api', typ: 'at+jwt' })
      .catch(() => { throw new UnauthorizedException(); });
    request.user = payload;

    const required = this.reflector.get<string[]>('scopes', context.getHandler()) ?? [];
    const granted = String(payload.scope ?? '').split(' ');
    if (!required.every((scope) => granted.includes(scope))) throw new ForbiddenException();
    return true;
  }
}
```

```ts
@Controller('orders')
@UseGuards(SharpIdGuard)
export class OrdersController {
  @Get()
  @Scopes('orders.read')
  list(@Req() req) { return { owner: req.user.sub, orders: [] }; }
}
```

### Service to service in TypeScript

A worker gets its own token with Client Credentials and caches it until shortly before it expires:

```ts
// tokenClient.ts
type Cached = { token: string; expiresAt: number };
let cached: Cached | undefined;

export async function serviceToken(): Promise<string> {
  if (cached && Date.now() < cached.expiresAt - 60_000) return cached.token;

  const credentials = Buffer.from(`${process.env.CLIENT_ID}:${process.env.CLIENT_SECRET}`).toString('base64');
  const response = await fetch('https://auth.example.com/connect/token', {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', Authorization: `Basic ${credentials}` },
    body: new URLSearchParams({ grant_type: 'client_credentials', scope: 'orders.read' }),
  });
  if (!response.ok) throw new Error(`Token request failed: ${response.status} ${await response.text()}`);

  const body = (await response.json()) as { access_token: string; expires_in: number };
  cached = { token: body.access_token, expiresAt: Date.now() + body.expires_in * 1000 };
  return cached.token;
}

// usage
const orders = await fetch('https://orders.example.com/orders', {
  headers: { Authorization: `Bearer ${await serviceToken()}` },
}).then((r) => r.json());
```

With `openid-client`, the same is `await oidc.clientCredentialsGrant(config, { scope: 'orders.read' })`.

### ASP.NET Core web app

Cookie authentication with the built-in OpenID Connect handler. Register the client with the redirect URI `https://shop.example.com/signin-oidc` and the post-logout URI `https://shop.example.com/signout-callback-oidc`.

```bash
dotnet add package Microsoft.AspNetCore.Authentication.OpenIdConnect
```

```csharp
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
    })
    .AddCookie()
    .AddOpenIdConnect(options =>
    {
        options.Authority = "https://auth.example.com/";
        options.ClientId = builder.Configuration["SharpId:ClientId"];
        options.ClientSecret = builder.Configuration["SharpId:ClientSecret"];
        options.ResponseType = "code";
        options.UsePkce = true;

        options.Scope.Clear();
        foreach (var scope in new[] { "openid", "profile", "email", "offline_access", "orders.read" })
        {
            options.Scope.Add(scope);
        }

        options.SaveTokens = true;                    // keeps access, refresh and id tokens in the cookie
        options.GetClaimsFromUserInfoEndpoint = true;
        options.MapInboundClaims = false;             // keep sub, email, amr as SharpId names them
        options.TokenValidationParameters.NameClaimType = "name";
    });

builder.Services.AddAuthorization();
builder.Services.AddControllersWithViews();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", (HttpContext http) => http.User.Identity?.IsAuthenticated == true
    ? Results.Text($"Hello {http.User.FindFirst("name")?.Value ?? http.User.FindFirst("email")?.Value}")
    : Results.Challenge());

app.MapGet("/orders", async (HttpContext http, IHttpClientFactory factory) =>
{
    var accessToken = await http.GetTokenAsync("access_token");
    var client = factory.CreateClient();
    client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
    return Results.Text(await client.GetStringAsync("https://orders.example.com/orders"), "application/json");
}).RequireAuthorization();

app.MapPost("/logout", () => Results.SignOut(
    new AuthenticationProperties { RedirectUri = "/" },
    [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]));

app.Run();
```

Roles are in the **access token only**, not in the `id_token`. If the web app itself authorizes by role, read them from the access token in `OnTokenValidated` and add them to the cookie principal, or let the API make role decisions. Refreshing tokens is up to the app; libraries such as [Duende.AccessTokenManagement.OpenIdConnect](https://github.com/DuendeSoftware/foss) automate it, and they must store the rotated refresh token every time.

### ASP.NET Core Web API

```bash
dotnet add package Microsoft.AspNetCore.Authentication.JwtBearer
```

```csharp
using Microsoft.AspNetCore.Authentication.JwtBearer;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = "https://auth.example.com/"; // discovery and JWKS come from here
        options.Audience = "orders-api";                 // the scope's resource
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidTypes = ["at+jwt"];
        options.TokenValidationParameters.NameClaimType = "sub";
        options.TokenValidationParameters.RoleClaimType = "role";
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("orders.read", policy => policy.RequireAssertion(context =>
        context.User.FindFirst("scope")?.Value.Split(' ').Contains("orders.read") == true))
    .AddPolicy("admin", policy => policy.RequireRole("admin"));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/orders", (HttpContext http) => new { owner = http.User.FindFirst("sub")?.Value, orders = Array.Empty<object>() })
    .RequireAuthorization("orders.read");

app.MapDelete("/orders/{id}", (string id) => Results.NoContent())
    .RequireAuthorization("orders.read", "admin");

app.Run();
```

The `role` claim is a JSON array; with `MapInboundClaims = false` each role becomes its own `role` claim, so `RequireRole` and `User.IsInRole` work.

### .NET worker with Client Credentials

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;

public sealed class SharpIdTokenClient(HttpClient http, IConfiguration configuration)
{
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _expiresAt.AddMinutes(-1))
        {
            return _token;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://auth.example.com/connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["scope"] = "orders.read",
            }),
        };
        var credentials = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
            $"{configuration["SharpId:ClientId"]}:{configuration["SharpId:ClientSecret"]}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = (await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken))!;

        _token = body.access_token;
        _expiresAt = DateTimeOffset.UtcNow.AddSeconds(body.expires_in);
        return _token;
    }

    private sealed record TokenResponse(string access_token, int expires_in);
}
```

Register it as a singleton (or behind a lock) so all calls share one cached token.

### Python API (FastAPI)

```bash
pip install fastapi uvicorn "pyjwt[crypto]"
```

```python
import jwt
from fastapi import Depends, FastAPI, HTTPException, Security
from fastapi.security import HTTPAuthorizationCredentials, HTTPBearer

ISSUER = "https://auth.example.com/"
AUDIENCE = "orders-api"
jwks = jwt.PyJWKClient(f"{ISSUER}.well-known/jwks", cache_keys=True)
bearer = HTTPBearer()

def access_token(credentials: HTTPAuthorizationCredentials = Security(bearer)) -> dict:
    try:
        key = jwks.get_signing_key_from_jwt(credentials.credentials)
        return jwt.decode(
            credentials.credentials,
            key.key,
            algorithms=["RS256"],
            audience=AUDIENCE,
            issuer=ISSUER,
        )
    except jwt.PyJWTError:
        raise HTTPException(status_code=401, headers={"WWW-Authenticate": "Bearer"})

def require_scope(scope: str):
    def check(token: dict = Depends(access_token)) -> dict:
        if scope not in token.get("scope", "").split():
            raise HTTPException(status_code=403)
        return token
    return check

app = FastAPI()

@app.get("/orders")
def orders(token: dict = Depends(require_scope("orders.read"))):
    return {"owner": token["sub"], "roles": token.get("role", []), "orders": []}
```

### Native and mobile apps

Native apps are `Public` clients: they cannot keep a secret, so PKCE protects the code. Follow RFC 8252 with a library such as [AppAuth](https://appauth.io) (iOS, Android), `react-native-app-auth`, or `expo-auth-session`.

- Open the authorization request in the **system browser** (ASWebAuthenticationSession, Custom Tabs), never in an embedded web view.
- Use a private-use scheme redirect such as `com.example.shop:/callback`, or a loopback redirect such as `http://127.0.0.1:7890/callback` for desktop apps. Redirect URIs match exactly, so register the exact URI, port included.
- Ask for `offline_access` to get a refresh token, keep it in the platform's secure storage (Keychain, Keystore), and replace it after every refresh.

`react-native-app-auth` configuration:

```ts
import { authorize, refresh } from 'react-native-app-auth';

const config = {
  issuer: 'https://auth.example.com/',
  clientId: 'shop-mobile',
  redirectUrl: 'com.example.shop:/callback',
  scopes: ['openid', 'profile', 'email', 'offline_access', 'orders.read'],
  usePKCE: true,
};

const result = await authorize(config);
const renewed = await refresh(config, { refreshToken: result.refreshToken });
```

---

## Example cases

### Case 1: Public sign-up for a SaaS product

Users register themselves, must confirm their email, and your own web app signs them in without a consent page.

```dotenv
Registration__Enabled=true
Email__Provider=Smtp
Email__RequireConfirmation=true
Email__From__Address=no-reply@acme.example
Email__Smtp__Host=smtp.acme.example
Branding__Name=Acme
Bootstrap__Clients__0__ClientId=acme-web
Bootstrap__Clients__0__Type=Confidential
Bootstrap__Clients__0__ClientSecret=...
Bootstrap__Clients__0__ConsentType=Implicit
Bootstrap__Clients__0__GrantTypes__0=authorization_code
Bootstrap__Clients__0__GrantTypes__1=refresh_token
Bootstrap__Clients__0__Scopes__0=openid
Bootstrap__Clients__0__Scopes__1=profile
Bootstrap__Clients__0__Scopes__2=email
Bootstrap__Clients__0__Scopes__3=offline_access
Bootstrap__Clients__0__RedirectUris__0=https://app.acme.example/callback
Bootstrap__Clients__0__PostLogoutRedirectUris__0=https://app.acme.example/
```

Send "Sign up" links to `https://auth.acme.example/account/register`, or start the normal login flow: the login page links to registration. A user with an unconfirmed email sees "Check your email" instead of getting a session.

### Case 2: Invite-only internal portal

Nobody can register; an administrator invites people, and roles decide what they see.

```dotenv
Registration__Enabled=false
Email__Provider=Smtp
Email__From__Address=it@corp.example
Email__Smtp__Host=smtp.corp.example
Bootstrap__AdminClientSecret=...
```

Invite a user: create them without a password, then send a password reset link, which works as an invitation and confirms the email when used.

```bash
USER_ID=$(curl -s -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" \
  -d '{"email":"ada@corp.example","firstName":"Ada","lastName":"Lovelace"}' \
  https://auth.corp.example/api/v1/users | jq -r .id)
```

```bash
curl -X POST -H "Authorization: Bearer $ADMIN" https://auth.corp.example/api/v1/users/$USER_ID/send-password-reset
```

```bash
curl -X PUT -H "Authorization: Bearer $ADMIN" https://auth.corp.example/api/v1/users/$USER_ID/roles/hr
```

The portal's API checks `role` in the access token. Offboarding is `POST /api/v1/users/{id}/deactivate`: refresh and `userinfo` fail for the user from then on, while access tokens already issued live until they expire (15 minutes by default).

### Case 3: Microservices with API scopes

A web app calls two APIs on behalf of the user, and a worker calls one of them on its own.

1. One scope per API permission, each with the API's resource:

   ```bash
   curl -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" \
     -d '{"name":"orders.read","displayName":"Read your orders","resources":["orders-api"]}' https://auth.example.com/api/v1/scopes
   ```

   ```bash
   curl -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" \
     -d '{"name":"invoices.read","displayName":"Read your invoices","resources":["invoices-api"]}' https://auth.example.com/api/v1/scopes
   ```

2. The web client lists both scopes; its access token then has `"aud": ["orders-api", "invoices-api"]`, and each API checks its own audience and scope.
3. The worker is a `Confidential` client with `client_credentials` and only `invoices.read`. Its tokens have `aud` `invoices-api` and `sub` equal to its client ID.
4. APIs validate offline through JWKS; nothing calls SharpId per request.

### Case 4: Third-party integration with consent

A partner's app reads a user's data with the user's permission and keeps access while the user is away.

- Create a `Confidential` client with `consentType: "Explicit"` and the scopes `openid offline_access orders.read`.
- The first sign-in shows the consent page with the client's display name and each scope's display name and description. The consent is stored and asked again only for new scopes, another `resource` or `prompt=consent`.
- Rotate the partner's secret with `POST /api/v1/clients/{id}/secret`, which returns the new secret once.
- Delete the client to revoke the partner: its authorizations and tokens go with it.

### Case 5: Mobile app with long sessions

- A `Public` client with `authorization_code`, `refresh_token`, a private-use redirect and `offline_access`.
- Raise the refresh token lifetime if users should stay signed in longer without opening the app: `Tokens__RefreshTokenLifetime=60.00:00:00` (up to 90 days). It slides with every refresh.
- When a user resets their password, every refresh token is revoked and the app must sign in again.

### Case 6: Step-up for sensitive actions

Before a sensitive action, such as changing a payout account, demand a fresh sign-in and MFA:

1. Send the user through `/connect/authorize` again with `prompt=login` (or `max_age=0`).
2. In the new `id_token`, check that `auth_time` is recent and that `amr` contains `mfa`.
3. If `amr` lacks `mfa`, ask the user to turn on two-factor authentication at `https://auth.example.com/account/security`.

### Case 7: Several brands

One deployment has one user pool and one brand. Run a deployment per brand, each with its own database (or database name), `Server__Issuer`, `Cache__InstanceName` and `Branding__...` settings. Brands that should share users must share a deployment and a brand name.

### Case 8: Signing with your own certificate

When a resource server must trust a certificate from your PKI, mount it and point SharpId at it:

```yaml
services:
  sharpid:
    volumes:
      - ./certs:/certs:ro
    environment:
      Keys__SigningCertificates__0__CertificatePath: /certs/signing-2027.crt
      Keys__SigningCertificates__0__KeyPath: /certs/signing-2027.key
      Keys__SigningCertificates__1__PfxPath: /certs/signing-2026.pfx
      Keys__SigningCertificates__1__PfxPassword: ${OLD_PFX_PASSWORD}
```

Entry 0 signs; the others stay in JWKS so tokens signed with them still validate. Before a certificate becomes entry 0, publish it as a further entry for 2 days. See [Signing keys and certificates](#signing-keys-and-certificates).

---

## Admin API

The Admin API manages clients, scopes, users and roles under `/api/v1`. It is off until `Bootstrap__AdminClientSecret` is set; then the `sharpid-admin` client exists and the routes answer.

### Getting an admin token

```bash
ADMIN=$(curl -s -u "sharpid-admin:$SHARPID_ADMIN_CLIENT_SECRET" \
  -d grant_type=client_credentials -d scope=sharpid.admin \
  https://auth.example.com/connect/token | jq -r .access_token)
```

The token carries `aud` `sharpid` and the `sharpid.admin` scope, which only `sharpid-admin` can get. Changing `Bootstrap__AdminClientSecret` and restarting rotates the secret. Keep the Admin API off the public internet if you can, for example with a proxy rule that allows `/api/` only from your network.

### Endpoints

| Method and path | Description |
|---|---|
| `GET /api/v1/clients` | List clients; those from a metadata document have `metadataClient: true` |
| `GET /api/v1/clients/{clientId}` | Get a client |
| `POST /api/v1/clients` | Create a client; a confidential client's secret is returned once |
| `PUT /api/v1/clients/{clientId}` | Replace a client (`clientId` and `type` cannot change) |
| `POST /api/v1/clients/{clientId}/secret` | Rotate a confidential client's secret, returned once |
| `DELETE /api/v1/clients/{clientId}` | Delete a client with its authorizations and tokens |
| `GET /api/v1/scopes` | List scopes, built-in ones first and marked `builtIn` |
| `GET /api/v1/scopes/{name}` | Get a scope |
| `POST /api/v1/scopes` | Create a scope (`name`, `displayName`, `description`, `resources`, `userOnly`) |
| `PUT /api/v1/scopes/{name}` | Replace a scope; a left-out `userOnly` becomes `false` |
| `DELETE /api/v1/scopes/{name}` | Delete a scope; 409 while a client uses it |
| `GET /api/v1/users?email=&role=` | List users, filtered by exact email and/or role |
| `GET /api/v1/users/{id}` | Get a user |
| `POST /api/v1/users` | Create a user (email, optional password, first name, last name, phone) |
| `PUT /api/v1/users/{id}` | Replace email and profile; left-out values are cleared |
| `POST /api/v1/users/{id}/password` | Set a password; ends sessions and revokes tokens |
| `POST /api/v1/users/{id}/send-confirmation` | Send an email confirmation link now |
| `POST /api/v1/users/{id}/send-password-reset` | Send a password reset (or invitation) link now |
| `POST /api/v1/users/{id}/unlock` | Lift a lockout |
| `DELETE /api/v1/users/{id}/mfa` | Remove the user's authenticator and recovery codes |
| `POST /api/v1/users/{id}/activate` | Activate a user |
| `POST /api/v1/users/{id}/deactivate` | Deactivate a user; voids their email links |
| `DELETE /api/v1/users/{id}` | Delete a user with their authorizations and tokens |
| `GET /api/v1/users/{id}/roles` | The user's roles |
| `PUT /api/v1/users/{id}/roles/{roleName}` | Give a role (204 also when the user already has it) |
| `DELETE /api/v1/users/{id}/roles/{roleName}` | Take a role away |
| `GET /api/v1/roles` | List roles |
| `GET /api/v1/roles/{name}` | Get a role |
| `POST /api/v1/roles` | Create a role (`name`, `description`) |
| `PUT /api/v1/roles/{name}` | Change a role's description |
| `DELETE /api/v1/roles/{name}` | Delete a role and remove it from every user |

A [metadata client](#connecting-mcp-and-other-ai-clients) has a URL as its ID, which goes into the path percent-encoded: `/api/v1/clients/https:%2F%2Fclient.example.com%2Foauth%2Fclient`. It can be read and deleted, while `PUT` and secret rotation answer 409 with `client.metadata_client`. A deleted one returns at its next sign-in; remove its host from `ClientMetadata__AllowedHosts` to block it. A proxy in front must pass `%2F` on unchanged.

The Admin API cannot turn MFA on, mark an email confirmed, change or delete `sharpid-admin`, or grant `sharpid.admin` to another client.

### Examples

Create a confidential web client:

```bash
curl -s -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" https://auth.example.com/api/v1/clients -d '{
  "clientId": "shop-web",
  "displayName": "Acme Shop",
  "type": "Confidential",
  "consentType": "Implicit",
  "grantTypes": ["authorization_code", "refresh_token"],
  "scopes": ["openid", "profile", "email", "offline_access", "orders.read"],
  "redirectUris": ["https://shop.example.com/callback"],
  "postLogoutRedirectUris": ["https://shop.example.com/"]
}'
```

```json
{
  "client": {
    "clientId": "shop-web",
    "displayName": "Acme Shop",
    "type": "Confidential",
    "consentType": "Implicit",
    "grantTypes": ["authorization_code", "refresh_token"],
    "scopes": ["openid", "profile", "email", "offline_access", "orders.read"],
    "redirectUris": ["https://shop.example.com/callback"],
    "postLogoutRedirectUris": ["https://shop.example.com/"]
  },
  "clientSecret": "shown-only-this-once"
}
```

Create a user with a password and find them by email:

```bash
curl -s -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" https://auth.example.com/api/v1/users \
  -d '{"email":"grace@example.com","password":"Sharp-Id-2026","firstName":"Grace","lastName":"Hopper","phoneNumber":"+905551234567"}'
```

```bash
curl -s -H "Authorization: Bearer $ADMIN" "https://auth.example.com/api/v1/users?email=grace@example.com"
```

```json
{
  "items": [
    {
      "id": "8c2b0d0e-5a3e-4f7a-9b8e-3c1f2d4a5b6c",
      "email": "grace@example.com",
      "firstName": "Grace",
      "lastName": "Hopper",
      "phoneNumber": "+905551234567",
      "emailConfirmed": false,
      "isActive": true,
      "hasPassword": true,
      "mfaEnabled": false,
      "lockedUntil": null,
      "createdAt": "2026-12-19T10:00:00+00:00",
      "updatedAt": "2026-12-19T10:00:00+00:00"
    }
  ],
  "total": 1
}
```

A small TypeScript helper for scripts:

```ts
const base = 'https://auth.example.com';

async function adminToken(): Promise<string> {
  const response = await fetch(`${base}/connect/token`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/x-www-form-urlencoded',
      Authorization: 'Basic ' + Buffer.from(`sharpid-admin:${process.env.SHARPID_ADMIN_CLIENT_SECRET}`).toString('base64'),
    },
    body: new URLSearchParams({ grant_type: 'client_credentials', scope: 'sharpid.admin' }),
  });
  return (await response.json()).access_token;
}

export async function admin<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await fetch(`${base}/api/v1${path}`, {
    method,
    headers: { Authorization: `Bearer ${await adminToken()}`, 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) throw new Error(JSON.stringify(await response.json()));
  return response.status === 204 ? (undefined as T) : response.json();
}

// await admin('POST', '/roles', { name: 'editor', description: 'Edits content' });
// await admin('PUT', `/users/${userId}/roles/editor`);
```

### Conventions

- Lists take `offset` and `limit` (default 50, at most 200) and return `{ "items": [...], "total": n }`.
- `PUT` replaces the whole resource; there are no ETags, so the last write wins.
- Enums are strings: `"Public"`, `"Confidential"`, `"Explicit"`, `"Implicit"`.
- Errors are RFC 9457 `ProblemDetails` with an `errors` array of `code`, `message` and `field`:

  ```json
  {
    "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
    "title": "Conflict",
    "status": 409,
    "detail": "A client with this ID already exists.",
    "traceId": "00-...",
    "errors": [
      { "code": "client.exists", "message": "A client with this ID already exists.", "field": "clientId" }
    ]
  }
  ```

  | Status | When |
  |---|---|
  | 400 | Validation failed |
  | 401 | No valid token |
  | 403 | The token lacks `sharpid.admin` |
  | 404 | Not found, or the Admin API is off |
  | 409 | Unique or concurrency conflict, or a rule such as a scope still in use |
  | 500 | Unexpected error, with a `traceId` to find in the logs |

- Every write is logged with the caller's `client_id`, the operation and the target's ID.
- The Admin API answers in English whatever `Accept-Language` says.

### API docs (Scalar)

With `ApiDocs__Enabled=true`, the OpenAPI document is at `/openapi/v1.json` and an interactive reference at `/scalar`. Paste an admin token as the bearer token to try requests. It is on by default only in the `Development` environment.

---

## Branding and localization

### Branding

| Setting | Default | Description |
|---|---|---|
| `Branding__Name` | `SharpId` | The product name on every page, in email subjects, as the email sender name and as the authenticator app's issuer. 1 to 64 characters |
| `Branding__LogoPath` | none | A `.svg`, `.png`, `.webp` or `.ico` file of at most 512 KB, shown above the page heading (at most 3rem high) with `Branding__Name` as its `alt` |
| `Branding__FaviconPath` | none | The browser tab icon, same formats and limit |
| `Branding__AccentColor` | `#2557d6` | Links and buttons in the light color scheme, as `#rrggbb` |
| `Branding__AccentColorDark` | `Branding__AccentColor`, or `#7aa2ff` when neither is set | The accent in the dark color scheme |

The files are read once at startup: a missing, unreadable, oversized or wrongly typed file stops startup with an error naming the setting. They are served at `/branding/logo` and `/branding/favicon` with a strict `Content-Security-Policy`, `X-Content-Type-Options: nosniff` and an ETag; pages link them with a content hash so browsers cache them for a year. An accent whose contrast against the page background (`#ffffff` light, `#14171c` dark) is below 4.5:1 logs a warning, so pick colors that keep text readable.

**Docker Compose:**

```yaml
services:
  sharpid:
    volumes:
      - ./branding:/branding:ro
    environment:
      Branding__Name: Acme ID
      Branding__LogoPath: /branding/logo.svg
      Branding__FaviconPath: /branding/favicon.png
      Branding__AccentColor: "#b0004a"
      Branding__AccentColorDark: "#ff8fb8"
```

**Kubernetes**, with the files in a ConfigMap (binary files such as PNG go in `binaryData`, which `kubectl create configmap --from-file` handles):

```bash
kubectl create configmap sharpid-branding -n sharpid --from-file=logo.svg --from-file=favicon.png
```

```yaml
# deployment patch
spec:
  template:
    spec:
      containers:
        - name: sharpid
          env:
            - { name: Branding__Name, value: Acme ID }
            - { name: Branding__LogoPath, value: /branding/logo.svg }
            - { name: Branding__FaviconPath, value: /branding/favicon.png }
            - { name: Branding__AccentColor, value: "#b0004a" }
          volumeMounts:
            - { name: branding, mountPath: /branding, readOnly: true }
      volumes:
        - name: branding
          configMap:
            name: sharpid-branding
```

Restart the pods after changing the files, since they are read at startup. Brand names and client names appear without Turkish case suffixes on Turkish pages, so any name reads correctly.

The consent page shows each API scope's `displayName` (or its name) with its `description` below; set both on your scopes for a clear consent screen.

### Localization

The login UI and the emails are written in **English** and **Turkish**.

- The language comes from the browser's `Accept-Language` header, with parent cultures as fallback (`tr-TR` reads `tr`). There is no language switcher, cookie or `ui_locales` parameter.
- `Localization__DefaultCulture` (`en` or `tr`, default `en`) serves browsers that match neither language, and is the language of emails the Admin API sends.
- Emails take the language of the request that caused them: a user who registered in Turkish gets a Turkish confirmation email.
- The Admin API and OpenID Connect error responses are always English.

---

## Email

Email turns on email confirmation, password reset and invitations.

| Setting | Default | Description |
|---|---|---|
| `Email__Provider` | `None` | `None` sends nothing: confirmation is optional and password reset is off (its routes answer 404). `Smtp` sends |
| `Email__RequireConfirmation` | `false` | Users with an unconfirmed email get no session. Needs `Smtp` |
| `Email__From__Address` | none | The sender, required for `Smtp` |
| `Email__From__Name` | `Branding__Name` | The sender's display name |
| `Email__Smtp__Host`, `__Port` | none, `587` | The SMTP server |
| `Email__Smtp__Username`, `__Password` | none | Signs in when a username is set |
| `Email__Smtp__Security` | `StartTls`, or `SslOnConnect` on port 465 | `Auto`, `None`, `StartTls`, `SslOnConnect`. `None` only for local servers such as Mailpit |
| `Email__ConfirmationTokenLifetime` | `1.00:00:00` | 1 hour to 7 days |
| `Email__PasswordResetTokenLifetime` | `01:00:00` | 5 minutes to 1 day |

Common providers:

```dotenv
# Amazon SES (SMTP interface)
Email__Smtp__Host=email-smtp.eu-west-1.amazonaws.com
Email__Smtp__Port=587
Email__Smtp__Username=<SMTP user name>
Email__Smtp__Password=<SMTP password>

# SendGrid
Email__Smtp__Host=smtp.sendgrid.net
Email__Smtp__Port=587
Email__Smtp__Username=apikey
Email__Smtp__Password=<API key>

# Implicit TLS
Email__Smtp__Port=465
```

How it behaves:

- Links in emails are built from `Server__Issuer`. Opening a link shows a page with a button, and only the button uses the token, so mail scanners that open links cannot use them up.
- Tokens are single-use, 32 random bytes, stored only as a hash. A new link replaces the previous one.
- Resend and forgot-password send at most one email per user and purpose a minute. Forgot-password answers the same whether or not the address exists.
- A password reset confirms the email too, signs nobody in and ends the user's sessions.
- Emails wait in an in-process queue; a failed delivery is logged as a warning and not retried, and emails still queued when the process stops are lost. Use a reliable SMTP relay.
- Logs name users by ID and never contain addresses, tokens or links.

---

## Security

### Personal data encryption

Email, phone, first name, last name and the TOTP secret are encrypted with **AES-256-GCM** before they reach the database. Each value is bound to its column, so ciphertext moved to another column fails to decrypt. Emails are found through an HMAC-SHA256 blind index. Recovery codes, password reset tokens and email confirmation tokens are stored only as hashes. Server signing and encryption keys and ASP.NET Core Data Protection keys are stored encrypted as well. Details: [ADR-0003](docs/adr/0003-field-encryption-and-blind-index.md).

All keys derive from `Encryption__MasterSecret` (at least 32 bytes) through HKDF-SHA256.

> **Back up the master secret apart from the database**, in a password manager or a secrets vault, before the first start. Without it the data and the server keys cannot be decrypted, and nobody can recover them.

### Master secret rotation

Rotate the master secret without downtime for reads:

1. Generate a new secret: `openssl rand -hex 32`.
2. Set it as `Encryption__MasterSecret` and move the old one to `Encryption__PreviousSecrets__0`:

   ```dotenv
   Encryption__MasterSecret=<new>
   Encryption__PreviousSecrets__0=<old>
   ```

3. **Restart all replicas together.** During a rolling update, replicas still on the old configuration cannot read records written with the new key.
4. The hourly `secret-rotation` job re-encrypts every encrypted row with the new key in batches of 500 and logs its progress. When it is done it logs that `Encryption__PreviousSecrets` can be removed.
5. Remove `Encryption__PreviousSecrets__0` and restart.

To abort, swap the values (`MasterSecret=<old>`, `PreviousSecrets__0=<new>`): the job then re-encrypts everything with the old key. A replica refuses to start when the secrets configured cannot be the ones the data uses, for example a new secret set without moving the old one to `PreviousSecrets`. Details: [ADR-0010](docs/adr/0010-secret-rotation-state-and-rolling-updates.md).

### Signing keys and certificates

- By default SharpId generates **RSA-2048** signing keys (RS256) and AES-256 encryption keys on the first start, stores them encrypted in the database and rotates them every 90 days. A new signing key appears in JWKS 2 days before it starts signing, so resource servers that cache JWKS learn it in time. A retired key is deleted once its successor has been in use for the refresh token lifetime plus a day.
- Each replica reloads the keys every hour.
- To sign with a mounted certificate instead, set `Keys__SigningCertificates__0__CertificatePath` and `__KeyPath` (PEM), or `__PfxPath` and `__PfxPassword`. Entry 0 signs, the others are published for verification. Certificates must be RSA, at least 2048 bits and not expired; they are read at startup. Switching between a certificate and database keys invalidates tokens signed with the previous key.
- Roll a certificate over in this order, so resource servers that cache JWKS know the new one before it signs:
  1. Add the new certificate as a further entry, after the current one, and restart every replica. It is published and does not sign yet.
  2. Wait 2 days, as the database keys do.
  3. Make the new certificate entry 0 with the old one after it, and restart.
  4. Keep the old one until the last token it signed has expired. Refresh tokens are signed too, so wait `Tokens__RefreshTokenLifetime` (14 days by default) from step 3, then remove it and restart.

  An expired certificate in the list stops startup, so begin at least 2 days plus the refresh token lifetime before the old one expires.

### Multi-factor authentication

- Users turn MFA on themselves at `/account/security` by scanning a QR code with any TOTP app (Google Authenticator, Microsoft Authenticator, 1Password, Aegis, ...) and entering a code. They get 10 single-use recovery codes, shown once.
- At sign-in, after the password, users with MFA enter a 6-digit code or a recovery code. The `id_token`'s `amr` tells your app which.
- Turning MFA off or generating new recovery codes asks for the password and a code.
- MFA is optional; there is no global or per-client requirement. Enforce it in your app by checking `amr`, as in [Case 6](#case-6-step-up-for-sensitive-actions).
- An administrator can remove a lost authenticator with `DELETE /api/v1/users/{id}/mfa`.

### Passwords, sessions and lockout

- Passwords are 8 to 128 characters with an uppercase letter, a lowercase letter, a digit and a special character, hashed with PBKDF2 (210,000 iterations or more). Hashes are upgraded at sign-in when you raise `PasswordHashing__Iterations`.
- The session cookie `__Host-sharpid` is HttpOnly, Secure and SameSite=Lax, lasts for the browser session and slides for 8 hours.
- Setting a password ends all of the user's sessions and revokes all their tokens; turning MFA on or off ends their other sessions.
- **Lockout**: 5 wrong passwords or MFA codes within a sliding hour lock the user for 15 minutes (configurable, cannot be turned off). During a lockout the login page still says "Invalid email or password.", so it reveals nothing. `POST /api/v1/users/{id}/unlock` or a password reset lifts it.
- Login errors never reveal whether an account exists. Registration does tell whether an email is taken ([ADR-0005](docs/adr/0005-registration-reveals-taken-emails.md)); turn registration off if that matters.

### Rate limiting

Per client IP (IPv6 grouped by /64) and per replica, with sliding windows:

| Policy | Default | Applies to |
|---|---|---|
| `Account` | 20 requests a minute | POSTs of login, MFA, security page, register, forgot and reset password, confirm and resend, `/account/validate-email` |
| `Token` | 120 requests a minute | `/connect/token` |
| `ClientMetadata` | 10 fetches a minute | Metadata documents of [clients](#connecting-mcp-and-other-ai-clients) without a usable stored copy |

Rejected requests get 429 with `Retry-After`. GET pages, authorize apart from those fetches, `userinfo`, end session and the Admin API are not limited.

Hosted AI clients call `/connect/token` for all their users from a few shared addresses, so raise `RateLimiting__Token__PermitLimit` for them. With 15-minute access tokens every active user refreshes about once in 15 minutes, so 120 requests a minute carry roughly 1,800 concurrently active users per address.

The limits work only when `Proxy__KnownNetworks` lets SharpId see real client addresses.

### Hardening checklist

- [ ] TLS in front, `Server__RequireHttps` left on, `Proxy__KnownNetworks` as narrow as possible.
- [ ] The master secret backed up apart from the database; secrets in `/run/secrets` or a secret store rather than plain files in a repository.
- [ ] A pinned image version, upgraded with each patch release.
- [ ] The Admin API turned off, or reachable only from your network.
- [ ] `ApiDocs__Enabled` left off in production.
- [ ] Logging levels for `OpenIddict` kept at `Warning` or higher: lower levels log whole requests and tokens.
- [ ] Redis protected with a password and TLS when used.
- [ ] Database backups tested by restoring them, together with the master secret.

---

## Operations

### Scaling and replicas

Any number of replicas can run against one database: keys, Data Protection, background job leases and lockout state live there. With more than one replica, set `Cache__Provider=Redis`; with `Memory`, another replica can show a changed client's display name or consent type for up to `Cache__EntryLifetime` (5 minutes). A failing Redis never fails a request: reads fall back to the database.

### Database and migrations

`Database__AutoMigrate=true` (the default) applies migrations at startup, retrying for about 25 seconds so replicas can race safely. `/health/ready` stays unhealthy while a migration is pending.

### Upgrades

1. Read the release notes.
2. Back up the database: migrations run at startup and are not rolled back by deploying the old version.
3. Change the pinned version and deploy. Swarm and Kubernetes replace replicas one at a time and wait for `/health/ready`.

Security fixes of the base image and the .NET runtime reach you through SharpId patch releases, so keep up with patch versions.

### Backups

Back up the database regularly, and the master secret once (and again after each rotation). Neither is useful without the other.

```bash
pg_dump -h db.internal -U sharpid sharpid > sharpid-$(date +%F).sql
```

### Background jobs

Jobs run on one replica at a time through a database lease.

| Job | Interval | Does |
|---|---|---|
| Token pruning | hourly | Removes expired tokens, ad-hoc authorizations and user tokens older than a day |
| Secret rotation | hourly | Re-encrypts data after a master secret change |
| Key rotation | daily | Creates and retires signing and encryption keys |
| Log retention | daily | Deletes log rows older than `Logging__RetentionDays` |

### Logging

Logs are structured JSON (compact Serilog format) on the console and, unless `Logging__Database__Enabled=false`, in the `Logs` table, kept for `Logging__RetentionDays` (30). They identify users by ID only and contain no personal data, passwords or tokens.

```dotenv
Serilog__MinimumLevel__Default=Information
Serilog__MinimumLevel__Override__Microsoft.AspNetCore=Warning
Serilog__MinimumLevel__Override__SharpId=Debug
```

Useful messages to alert on: refresh token reuse ("used again"), lockouts ("locked out"), rate limit rejections ("Rate limit"), failed email deliveries, and the secret rotation job's warnings.

```sql
SELECT "Timestamp", "Level", "Message" FROM "Logs" ORDER BY "Timestamp" DESC LIMIT 50;
```

---

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| Startup stops with an error naming a setting | The value is missing, malformed or out of range. The message says which; see [docs/configuration.md](docs/configuration.md) |
| Sign-in fails behind the proxy; OpenID Connect endpoints answer that the server only accepts HTTPS requests | SharpId does not trust the proxy's `X-Forwarded-Proto`. Set `Proxy__KnownNetworks__0` to the proxy's network |
| Every user gets 429 at the same time | Same cause: all clients share the proxy's address. Set `Proxy__KnownNetworks__0` |
| Requests answer 503 right after start | The server keys are not loaded yet; wait for `/health/ready` |
| `/health/ready` stays unhealthy | The database is unreachable or a migration is pending. Check the logs and `Database__ConnectionString` |
| Client library says the issuer does not match | The issuer is `https://auth.example.com/` with a trailing slash. Configure it exactly so |
| `redirect_uri` rejected | Redirect URIs match exactly: scheme, host, port, path and trailing slash. Register the exact URI |
| `invalid_scope` | A metadata client asked for a scope that is not in `ClientMetadata__AllowedScopes`, the scope does not exist, a user-only scope was asked with Client Credentials, `sharpid.admin` was asked in the code flow, or an API scope does not list the requested `resource` |
| `invalid_target` | No scope lists the `resource` exactly as sent (check the trailing slash), the request has more than one, none of its scopes belongs to it, or a code or refresh token was redeemed for another resource than it was granted for |
| `invalid_request` saying the client may not use the scope | The registered client does not list the scope. Add it to the client's `scopes` |
| `invalid_request` naming `resource` | The value is not an absolute URL or has a fragment. Names such as `orders-api` cannot be requested; leave `resource` out |
| `invalid_client` | Wrong secret, or the secret was not URL-encoded in Basic authentication. Use hex secrets |
| `invalid_client` for a `client_id` that is a URL | `ClientMetadata__Enabled` is off, the host is not in `ClientMetadata__AllowedHosts` exactly as in the URL, the host resolves to a private address, or the document is invalid. The error page and the log name the reason |
| `temporarily_unavailable` for a `client_id` that is a URL | With 503, SharpId cannot reach the client's host: check DNS and outbound HTTPS, which does not use a proxy. With 429, one address asked too often for clients SharpId has no usable copy of: see `RateLimiting__ClientMetadata__PermitLimit` |
| An AI client's users get 429 from `/connect/token` | They share the client's addresses. Raise `RateLimiting__Token__PermitLimit` |
| `invalid_grant` on refresh | The refresh token was already used (reuse revokes the whole authorization), it expired, the user changed their password, the user is deactivated or deleted, or a metadata client's grant has a scope no longer in `ClientMetadata__AllowedScopes` |
| No refresh token | Ask for `offline_access`, and give the client the `refresh_token` grant |
| No `role` in the `id_token` or `userinfo` | By design: roles are in the access token only |
| No `aud` in the access token | None of the granted scopes has a resource. Add one to the API scope |
| CORS error from a browser app | SharpId sends no CORS headers in v1. Use a [backend for frontend](#react-or-other-spa-with-a-backend-for-frontend) |
| Admin API answers 404 | `Bootstrap__AdminClientSecret` is not set |
| Admin API answers 401 or 403 | The token is missing, expired, or was requested without `scope=sharpid.admin` |
| No emails arrive | Check `Email__Provider=Smtp`, the `Email__Smtp__Security` mode your server needs (`None` for Mailpit), and the warnings in the logs |
| Forgot password page answers 404 | `Email__Provider` is `None` |
| A user is locked out | `POST /api/v1/users/{id}/unlock`, or wait for `Lockout__Duration` |
| A user lost their authenticator and recovery codes | `DELETE /api/v1/users/{id}/mfa` |
| A replica refuses to start after a secret change | The configured secrets do not match the data. Put the old secret into `Encryption__PreviousSecrets__0`; see [Master secret rotation](#master-secret-rotation) |
| Pages show no logo after changing the file | Files are read at startup; restart the replicas |

---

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

Or run the server from its Docker image with test clients already declared:

```bash
docker compose -f docker-compose.dev.yml --profile app up -d --build sharpid
```

To try every feature by hand with the `dev/oidc.py` test client, follow [docs/manual-testing.md](docs/manual-testing.md).

Build and test:

```bash
dotnet build SharpId.slnx
```

```bash
dotnet test --solution SharpId.slnx
```

The solution follows a layered architecture (`Api -> Infrastructure, Persistence -> Application -> Domain`) that `SharpId.Architecture.Tests` enforces. Read [docs/design.md](docs/design.md) before changing behavior and [docs/adr](docs/adr) before changing a decision.

---

## Further documentation

| Document | Contents |
|---|---|
| [docs/deployment.md](docs/deployment.md) | TLS proxy, upgrades, backups, and the Compose, Swarm and Kubernetes samples step by step |
| [docs/configuration.md](docs/configuration.md) | Every setting with its default and allowed values |
| [docs/manual-testing.md](docs/manual-testing.md) | A hands-on tour of every feature on a local stack |
| [docs/design.md](docs/design.md) | The approved v1 design |
| [docs/adr](docs/adr) | Architecture decision records |
| [GLOSSARY.md](GLOSSARY.md) | Canonical terms |

## License

[Apache-2.0](LICENSE)
