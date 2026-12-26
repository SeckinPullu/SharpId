# Manual testing

Runs SharpId from its Docker image against PostgreSQL and walks through the features delivered so far. Everything here is for local development only.

Requires Docker and Python 3 on the path as `python` (for the test client); where `python` is missing or Python 2, run the commands with `python3`.

## Start the stack

Build the image and start the server with its database:

```bash
docker compose -f docker-compose.dev.yml --profile app up -d --build sharpid
```

Wait until it is ready:

```bash
curl -i http://localhost:8080/health/ready
```

The server listens on `http://localhost:8080` with `Server__RequireHttps` off and sends its emails to Mailpit, whose inbox is at `http://localhost:8025`. Its logs:

```bash
docker compose -f docker-compose.dev.yml logs -f sharpid
```

## Test clients

`docker-compose.dev.yml` declares the test clients and the `orders.read` scope (resource `orders-api`) through `Bootstrap__...` settings, so the first start creates them. Later starts leave them as they are, which keeps changes made through the Admin API. A database created before slice 7 holds older copies of these clients; reset it (see the end of this guide) to get the declared ones.

| Client | Type | Used for |
|---|---|---|
| `sharpid-web` | Public, PKCE, explicit consent | Authorization Code, refresh tokens, end session. Redirects to `http://localhost:5555/callback` |
| `sharpid-service` | Confidential, secret `sharpid-service-dev-secret-not-for-real-use` | Client Credentials with `orders.read` |
| `sharpid-admin` | Confidential, secret `sharpid-admin-dev-secret-not-for-real-use` | The Admin API |

## The test client

`dev/oidc.py` plays the client. It opens the browser, catches the redirect on port 5555 and keeps tokens in `dev/.tokens.json`. Add `--no-browser` before the command to print the URL instead.

| Command | What it does |
|---|---|
| `python dev/oidc.py discovery` | Prints discovery and JWKS |
| `python dev/oidc.py login` | Authorization Code with PKCE, scopes `openid profile email phone offline_access` |
| `python dev/oidc.py login --scope "openid email"` | Logs in without a refresh token |
| `python dev/oidc.py login --prompt consent` | Shows the consent page again |
| `python dev/oidc.py login --scope "openid meetings.read" --resource https://mcp.example.com/mcp` | Asks for tokens for one API; `refresh` and `service` take `--resource` too |
| `python dev/oidc.py userinfo` | Calls `userinfo` with the saved access token |
| `python dev/oidc.py refresh` | Redeems the refresh token and saves the new one |
| `python dev/oidc.py reuse` | Replays the previous refresh token, then tries the newest one |
| `python dev/oidc.py logout` | Ends the session and catches the post logout redirect |
| `python dev/oidc.py service` | Client Credentials |
| `python dev/oidc.py service --scope email` | Client Credentials asking for a user-only scope |
| `python dev/oidc.py service --secret wrong` | Client Credentials with a wrong secret |
| `python dev/oidc.py service --scope orders.read` | Client Credentials for an API scope |
| `python dev/oidc.py admin` | Gets an admin token and prints it |
| `python dev/oidc.py admin GET /api/v1/clients` | Calls the Admin API with an admin token; add a JSON body after the path for `POST` and `PUT` |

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

4. `service --scope orders.read` returns an access token whose `aud` is `orders-api`; tokens without a scope that has resources carry no `aud`.

### Admin API

1. `admin GET /api/v1/clients` lists `sharpid-admin`, `sharpid-web` and `sharpid-service`; `admin GET /api/v1/scopes` lists the built-in scopes first.
2. Create a scope and a client that uses it; the response shows the generated secret once:

   ```bash
   python dev/oidc.py admin POST /api/v1/scopes '{"name": "invoices.read", "resources": ["invoices-api"]}'
   python dev/oidc.py admin POST /api/v1/clients '{"clientId": "invoices-worker", "type": "Confidential", "grantTypes": ["client_credentials"], "scopes": ["invoices.read"]}'
   ```

3. `admin DELETE /api/v1/scopes/invoices.read` answers 409 naming `invoices-worker`; delete the client first, then the scope.
4. `admin POST /api/v1/clients/sharpid-service/secret` rotates the service secret, after which `service` returns `invalid_client`. Reset the stack to get the declared secret back.
5. Without a token, `curl -i http://localhost:8080/api/v1/clients` answers 401 with problem details.
6. Scalar lists the Admin API at `http://localhost:8080/scalar`; paste the token from `admin` as the bearer token to try requests.

### Resource indicators

1. Create a scope for an MCP server that only users can grant, and allow it for the web client:

   ```bash
   python dev/oidc.py admin POST /api/v1/scopes '{"name": "meetings.read", "displayName": "Read your meetings", "resources": ["https://mcp.example.com/mcp"], "userOnly": true}'
   python dev/oidc.py admin PUT /api/v1/clients/sharpid-web '{"type": "Public", "displayName": "SharpId Test Web", "grantTypes": ["authorization_code", "refresh_token"], "scopes": ["openid", "profile", "email", "phone", "offline_access", "orders.read", "meetings.read"], "redirectUris": ["http://localhost:5555/callback"], "postLogoutRedirectUris": ["http://localhost:5555/signed-out"]}'
   ```

2. `login --scope "openid offline_access meetings.read" --resource https://mcp.example.com/mcp` asks for consent and returns an access token whose `aud` is `https://mcp.example.com/mcp`; the `id_token` does not mention it. Running it again asks for no consent, and the same `login` without `--resource` asks once more.
3. After a `login` with `--resource`, `refresh` and `refresh --resource https://mcp.example.com/mcp` keep the `aud`. `refresh --resource https://mcp.example.com/mcp/` returns `invalid_target`, and `refresh` still works afterwards.
4. In the browser, `login --scope "openid orders.read meetings.read" --resource https://mcp.example.com/mcp` shows `invalid_scope`, and `login --scope openid --resource https://mcp.example.com/mcp` shows `invalid_target`. These errors stay in the browser, so stop the script with Ctrl+C.
5. `service --scope orders.read --resource https://mcp.example.com/mcp` returns `invalid_scope`, and `service --scope meetings.read` does too, since the scope is user-only.
6. Allowing `meetings.read` for `sharpid-service` is refused with 400:

   ```bash
   python dev/oidc.py admin PUT /api/v1/clients/sharpid-service '{"type": "Confidential", "grantTypes": ["client_credentials"], "scopes": ["meetings.read"]}'
   ```

### Client metadata documents

Needs a public https host you control that serves a static file, since SharpId never connects to private addresses. The examples use `client.example.com`.

1. Publish this as `https://client.example.com/oauth/client-metadata`:

   ```json
   {
     "client_id": "https://client.example.com/oauth/client-metadata",
     "client_name": "Example Assistant",
     "application_type": "native",
     "redirect_uris": ["http://localhost/callback"],
     "token_endpoint_auth_method": "none"
   }
   ```

2. Add these lines to the `environment` of `sharpid` in `docker-compose.dev.yml` and run `docker compose -f docker-compose.dev.yml up -d sharpid`:

   ```yaml
   ClientMetadata__Enabled: "true"
   ClientMetadata__AllowedHosts__0: client.example.com
   ClientMetadata__AllowedScopes__0: openid
   ```

   `curl -s http://localhost:8080/.well-known/openid-configuration | grep -o "client_id_metadata_document_supported[^,}]*"` prints `client_id_metadata_document_supported":true`.
3. Open this address in the browser. After signing in, the consent page shows `Example Assistant` with a note that the name is unchecked, the hosts `client.example.com` and `localhost`, and the warning about programs on this computer. Any port in `redirect_uri` works:

   ```text
   http://localhost:8080/connect/authorize?response_type=code&scope=openid&client_id=https%3A%2F%2Fclient.example.com%2Foauth%2Fclient-metadata&redirect_uri=http%3A%2F%2Flocalhost%3A3118%2Fcallback&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256
   ```

4. The same address with `scope=openid%20email` shows the error page with `invalid_scope`, and with another host in `client_id` it shows `invalid_client`. A browser set to Turkish shows the page in Turkish.
5. `admin GET /api/v1/clients` lists the client with `metadataClient` `true`, and `admin DELETE /api/v1/clients/https:%2F%2Fclient.example.com%2Foauth%2Fclient-metadata` removes it until the next sign-in.

### Users and roles

1. Create a role and give it to the user you registered with `login`; the user's ID comes from the email filter:

   ```bash
   python dev/oidc.py admin POST /api/v1/roles '{"name": "editor", "description": "Edits content"}'
   python dev/oidc.py admin GET "/api/v1/users?email=you@example.com"
   python dev/oidc.py admin PUT /api/v1/users/<id>/roles/editor
   ```

2. `refresh` returns an access token whose `role` is `["editor"]`; the `id_token` and `userinfo` have no `role`.
3. `admin DELETE /api/v1/users/<id>/roles/editor`, then `refresh` again: the new access token has no `role`.
4. `admin POST /api/v1/users '{"email": "nopass@example.com"}'` creates a user without a password, who cannot sign in until `admin POST /api/v1/users/<id>/password '{"password": "Sharp-Id-2026"}'` sets one.
5. `admin POST /api/v1/users/<id>/deactivate` makes the next `refresh` of that user fail with `invalid_grant`.

### Email

Every email the server sends lands in Mailpit at `http://localhost:8025`. Mailpit offers no TLS, so `docker-compose.dev.yml` sets `Email__Smtp__Security: None`; without it the server would require STARTTLS and every email would fail.

1. Register a new user through `login`. Mailpit shows **Confirm your email for SharpId**. Its link opens a page with a **Confirm my email** button; opening the link alone confirms nothing. Press it: the page says **Your email is confirmed**, and `admin GET "/api/v1/users?email=you@example.com"` shows `"emailConfirmed": true`. Submitting the same link again says it is invalid or has expired.
2. On the login page choose **Forgot your password?** and enter the email. An unknown address gets the same answer and no email. Asking again within a minute sends nothing either.
3. Open the reset link and choose a new password: the browser lands on the login page with **Your password has been changed.** Now `refresh` fails with `invalid_grant`, and `login` asks for the password again but not for consent.
4. `admin POST /api/v1/users/<id>/send-password-reset` sends a new link at once and answers 204; `admin POST /api/v1/users/<id>/send-confirmation` answers 409 for a confirmed email.
5. Restart with confirmation required:

   ```bash
   SHARPID_REQUIRE_CONFIRMATION=true docker compose -f docker-compose.dev.yml --profile app up -d sharpid
   ```

   Register another user: the page says **Check your email** and no session starts. Signing in with the right password shows **Confirm your email** with a button that sends the link again; a wrong password still says "Invalid email or password." Once the email is confirmed, signing in works.
6. The server log names users by ID only, without addresses or links:

   ```bash
   docker compose -f docker-compose.dev.yml logs sharpid | grep "email for user"
   ```

7. Stop Mailpit with `docker compose -f docker-compose.dev.yml stop mailpit` and ask for a reset: the page answers as before, and the log has `Sending the PasswordReset email for user ... failed` as a warning. `docker compose -f docker-compose.dev.yml start mailpit` brings it back; the lost email is not sent again.

### Lockout and rate limiting

1. On the login page sign in five times with the email you registered and a wrong password. Every attempt says "Invalid email or password.", and so does a sixth with the right password.
2. `admin GET "/api/v1/users?email=you@example.com"` shows `lockedUntil` 15 minutes ahead. The log names the user by ID only:

   ```bash
   docker compose -f docker-compose.dev.yml logs sharpid | grep "locked out\|during a lockout"
   ```

3. `admin POST /api/v1/users/<id>/unlock` answers 204, `lockedUntil` reads `null` again and the right password signs in. A password reset lifts a lockout too.
4. Send 21 posts to the email validation helper: the antiforgery check answers 400 until the 20 requests a minute that every account form shares are used up, then the limiter answers 429 with `Retry-After`:

   ```bash
   for i in $(seq 21); do curl -s -o /dev/null -w "%{http_code} " -H "Content-Type: application/json" -d '{}' http://localhost:8080/account/validate-email; done; echo
   curl -si -H "Content-Type: application/json" -d '{}' http://localhost:8080/account/validate-email | grep -i "^HTTP\|retry-after"
   ```

   The login page still opens, since GET pages are not limited, but submitting a form shows "Too many attempts. Try again in a minute." until the window has passed. `docker compose -f docker-compose.dev.yml logs sharpid | grep "Rate limit"` shows the policy and the path, without the IP.
5. `/connect/token` allows 120 requests a minute, so the same loop with `seq 121` and `curl -X POST http://localhost:8080/connect/token` answers `invalid_request` until it ends in 429 with an empty body.

### Multi-factor authentication

Needs an authenticator app, or any TOTP tool that takes the secret in base32.

1. Sign in with `login`, open `http://localhost:8080/account/security` and choose **Turn on two-factor authentication**. The page shows a QR code and the secret in groups of 4. Scan it, or enter the secret by hand; nothing is stored yet:

   ```bash
   docker compose -f docker-compose.dev.yml exec postgres psql -U sharpid -d sharpid -c 'SELECT "TotpSecret" IS NOT NULL AS mfa FROM "Users"'
   ```

2. Enter the 6-digit code. The page shows 10 recovery codes, once; copy them. Reloading `/account/security` shows only **You have 10 recovery codes left.** and the database holds the secret encrypted and the codes as hashes (`SELECT "CodeHash" FROM "UserRecoveryCodes"`).
3. `admin GET "/api/v1/users?email=you@example.com"` shows `"mfaEnabled": true`. A session you opened in another browser before step 2 is signed out at its next `login`.
4. Run `login --prompt login`: after the password the page asks for a code. Enter an authenticator code and the browser continues. The `id_token` has `"amr": ["pwd", "otp", "mfa"]`; the access token and `userinfo` have no `amr`, and `refresh` keeps it in the new `id_token`.
5. Sign out with `logout` and sign in again, using a recovery code this time (dashes, spaces and capitals do not matter). The `id_token` has `"amr": ["pwd", "mfa"]`. Using the same code a second time says "Invalid code."; the log has `Recovery code used by user ... 9 left`:

   ```bash
   docker compose -f docker-compose.dev.yml logs sharpid | grep "MFA\|Recovery codes\|Recovery code used"
   ```

6. Enter a wrong code five times on the challenge page: the fifth attempt locks the user, and the next page says "Too many attempts. Try again later." The login page answers "Invalid email or password." until `admin POST /api/v1/users/<id>/unlock`.
7. On `/account/security` generate new recovery codes with the password and a code: the old codes stop working. Turning MFA off asks for the password and a code too; afterwards the other sessions are signed out and `login` asks for the password only.
8. Turn MFA on again and run `admin DELETE /api/v1/users/<id>/mfa`: it answers 204, `mfaEnabled` reads `false`, and the user signs in with the password alone. Running it again answers 204 and ends no session.

### Cache

The server caches the clients it reads on authorize requests, and the scopes the consent page shows, in Redis.

1. After a `login`, the web client's entry is in Redis:

   ```bash
   docker compose -f docker-compose.dev.yml exec redis redis-cli --scan --pattern 'sharpid:*'
   ```

   It lists `sharpid:v1:client:sharpid-web`. After `login --scope "openid orders.read" --prompt consent` it lists `sharpid:v1:scope:orders.read` too; the OpenID Connect scopes are never cached.
2. Changing or deleting the client or the scope through the Admin API removes its entry, and the next `login` stores it again.
3. Stop Redis with `docker compose -f docker-compose.dev.yml stop redis`: `login` still works, and the server logs `Reading cache entry v1:client:sharpid-web failed` as a warning. `docker compose -f docker-compose.dev.yml start redis` brings the cache back.

### Logout

`logout` shows the sign-out page; after **Sign out** the browser returns to `http://localhost:5555/signed-out` and the terminal prints the echoed `state`.

### Language

1. Set the browser's preferred language to Turkish (in Chrome: Settings, Languages, move Turkish to the top) and run `login`. The login, consent, security and sign-out pages are in Turkish, with the formal "siz" address. The brand and client names appear without Turkish case suffixes.
2. On the register page, type a short password and a different confirmation: the live hints and the errors after submitting are in Turkish. A wrong password on the login page says "E-posta adresi ya da parola hatalı."
3. Register a new user and ask for a password reset: both emails in Mailpit are in Turkish, with Turkish lifetimes such as "1 saat".
4. Switch the browser back to English: the same pages and new emails are in English. A language other than English or Turkish gets `Localization__DefaultCulture`, `en` unless set.
5. The headers show the culture:

   ```bash
   curl -si -H "Accept-Language: tr-TR,tr;q=0.9" http://localhost:8080/account/login | grep -i "^content-language\|^vary\|<html"
   ```

   It prints `Content-Language: tr`, a `Vary` that includes `Accept-Language` and `<html lang="tr">`.
6. The Admin API stays English whatever the caller sends: `curl -s -H "Accept-Language: tr" -H "Authorization: Bearer <admin token>" "http://localhost:8080/api/v1/users?limit=abc"` answers "The value 'abc' is not valid.".

### Branding

1. Put a logo and a favicon next to the compose file and start the server with them and two accent colors:

   ```bash
   mkdir -p branding && cp /path/to/logo.svg branding/logo.svg && cp /path/to/favicon.png branding/favicon.png
   cat > docker-compose.branding.yml <<'YAML'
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
   YAML
   docker compose -f docker-compose.dev.yml -f docker-compose.branding.yml --profile app up -d sharpid
   ```

2. The login page shows the logo above the heading, at most 3rem high, and the tab shows the favicon. Links and buttons use `#b0004a`, and `#ff8fb8` when the system is in dark mode. Without `Branding__AccentColorDark` dark mode uses the light accent.
3. The files are served at `/branding/logo` and `/branding/favicon` with their security and cache headers, and a repeat with the ETag answers 304:

   ```bash
   curl -si http://localhost:8080/branding/logo | grep -i "^HTTP\|^content-type\|^content-security-policy\|^x-content-type-options\|^cache-control\|^etag"
   curl -si -H 'If-None-Match: "<etag>"' http://localhost:8080/branding/logo | head -1
   ```

4. Set `Branding__AccentColor: "#ffff00"` and restart: the log warns that `Branding:AccentColor` has too little contrast against the light background. A logo path that does not exist, a file over 512 KB or a color such as `red` stops startup with an error naming the setting.
5. Remove `docker-compose.branding.yml` and the `branding` folder and restart without the override: the pages have no logo or favicon, and `/branding/logo` answers 404.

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
