# Manual testing

Runs SharpId from its Docker image against PostgreSQL and walks through the features delivered so far. Everything here is for local development only.

Requires Docker, the .NET 10 SDK (for the client seeder) and Python 3 on the path as `python` (for the test client); where `python` is missing or Python 2, run the commands with `python3`.

## Start the stack

Build the image and start the server with its database:

```bash
docker compose -f docker-compose.dev.yml --profile app up -d --build sharpid
```

Wait until it is ready:

```bash
curl -i http://localhost:8080/health/ready
```

The server listens on `http://localhost:8080` with `Server__RequireHttps` off. Its logs:

```bash
docker compose -f docker-compose.dev.yml logs -f sharpid
```

## Register the test clients

The Admin API arrives in slice 7, so a seeder writes two clients straight to the database. Running it again recreates them and drops their tokens.

```bash
dotnet run dev/SeedClients.cs
```

| Client | Type | Used for |
|---|---|---|
| `sharpid-web` | Public, PKCE, explicit consent | Authorization Code, refresh tokens, end session. Redirects to `http://localhost:5555/callback` |
| `sharpid-service` | Confidential, secret `sharpid-service-dev-secret` | Client Credentials |

## The test client

`dev/oidc.py` plays the client. It opens the browser, catches the redirect on port 5555 and keeps tokens in `dev/.tokens.json`. Add `--no-browser` before the command to print the URL instead.

| Command | What it does |
|---|---|
| `python dev/oidc.py discovery` | Prints discovery and JWKS |
| `python dev/oidc.py login` | Authorization Code with PKCE, scopes `openid profile email phone offline_access` |
| `python dev/oidc.py login --scope "openid email"` | Logs in without a refresh token |
| `python dev/oidc.py login --prompt consent` | Shows the consent page again |
| `python dev/oidc.py userinfo` | Calls `userinfo` with the saved access token |
| `python dev/oidc.py refresh` | Redeems the refresh token and saves the new one |
| `python dev/oidc.py reuse` | Replays the previous refresh token, then tries the newest one |
| `python dev/oidc.py logout` | Ends the session and catches the post logout redirect |
| `python dev/oidc.py service` | Client Credentials |
| `python dev/oidc.py service --scope email` | Client Credentials asking for a user scope |
| `python dev/oidc.py service --secret wrong` | Client Credentials with a wrong secret |

## Scenarios

### Users and sign-in

1. Run `login`. The browser lands on the login page; choose **Create one** and register.
2. The consent page lists the requested scopes, with **Stay connected while you are away** for `offline_access`. Allow it.
3. The terminal prints the token response and the decoded `id_token` and access token. A refresh token is present.
4. Run `login` again: the session cookie skips the login page and the stored consent skips the consent page.

### Refresh token rotation and reuse

1. `refresh` returns a new refresh token; `auth_time` in the new `id_token` matches the first one.
2. `reuse` replays the used refresh token: `invalid_grant`, and the newest refresh token is revoked too.
3. The server log has a warning naming the user ID, the client and the authorization:

   ```bash
   docker compose -f docker-compose.dev.yml logs sharpid | grep "used again"
   ```

### Client Credentials

1. `service` returns an access token whose `sub` is `sharpid-service`, with no `id_token` or refresh token.
2. `service --scope email` returns `invalid_scope`.
3. `service --secret wrong` returns `invalid_client`.

### Logout

`logout` shows the sign-out page; after **Sign out** the browser returns to `http://localhost:5555/signed-out` and the terminal prints the echoed `state`.

### Data in the database

Personal data is encrypted, background job leases and server keys are visible:

```bash
docker compose -f docker-compose.dev.yml exec postgres psql -U sharpid -d sharpid
```

```sql
SELECT "Id", "Email" FROM "Users";
SELECT "Name", "Holder", "LockedUntil", "NextRunAt" FROM "JobLeases";
SELECT "Purpose", "Generation", "CreatedAt" FROM "ServerKeys";
SELECT "Timestamp", "Level", "Message" FROM "Logs" ORDER BY "Timestamp" DESC LIMIT 20;
```

### Mounted signing certificate

1. Create a development certificate:

   ```bash
   mkdir -p dev/certs && openssl req -x509 -newkey rsa:2048 -nodes -keyout dev/certs/signing.key -out dev/certs/signing.crt -days 365 -subj "/CN=SharpId dev signing" && chmod 644 dev/certs/signing.key
   ```

2. Restart with the certificate override:

   ```bash
   docker compose -f docker-compose.dev.yml -f dev/compose.cert.yml --profile app up -d sharpid
   ```

3. `discovery` shows a single signing key whose `kid` is the certificate hash, and new tokens carry that `kid`. Tokens signed before the switch no longer validate.
4. Start without the override to go back to the database signing keys.

## Reset

Stop everything and delete the database:

```bash
docker compose -f docker-compose.dev.yml --profile app down -v
```
