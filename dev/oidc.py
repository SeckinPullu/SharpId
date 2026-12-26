#!/usr/bin/env python
"""Local development only: plays an OIDC client against SharpId for the manual test guide.

Uses the clients docker-compose.dev.yml declares. Tokens are kept in dev/.tokens.json between commands.
--issuer and --ca-file point it at another server, such as a deployment sample behind Caddy's internal CA.
"""

import argparse
import base64
import hashlib
import http.server
import json
import secrets
import ssl
import sys
import urllib.error
import urllib.parse
import urllib.request
import webbrowser
from pathlib import Path

ISSUER = "http://localhost:8080"
WEB_CLIENT = "sharpid-web"
SERVICE_CLIENT = "sharpid-service"
SERVICE_SECRET = "sharpid-service-dev-secret-not-for-real-use"
ADMIN_CLIENT = "sharpid-admin"
ADMIN_SECRET = "sharpid-admin-dev-secret-not-for-real-use"
CALLBACK_PORT = 5555
REDIRECT_URI = f"http://localhost:{CALLBACK_PORT}/callback"
POST_LOGOUT_URI = f"http://localhost:{CALLBACK_PORT}/signed-out"
TOKENS = Path(__file__).with_name(".tokens.json")
SSL_CONTEXT: ssl.SSLContext | None = None


def b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def decode_jwt(token: str) -> dict:
    payload = token.split(".")[1]
    return json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))


def show(title: str, value) -> None:
    print(f"\n== {title}")
    print(json.dumps(value, indent=2, ensure_ascii=False) if not isinstance(value, str) else value)


def request(url: str, form: dict | None = None, token: str | None = None) -> tuple[int, dict | str]:
    data = urllib.parse.urlencode(form).encode() if form is not None else None
    req = urllib.request.Request(url, data=data)
    if token:
        req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req, context=SSL_CONTEXT) as response:
            status, body = response.status, response.read().decode()
    except urllib.error.HTTPError as error:
        status, body = error.code, error.read().decode()
    try:
        return status, json.loads(body)
    except json.JSONDecodeError:
        return status, body


def load_tokens() -> dict:
    if not TOKENS.exists():
        sys.exit("No tokens yet; run `login` first.")
    return json.loads(TOKENS.read_text())


def save_tokens(tokens: dict) -> None:
    TOKENS.write_text(json.dumps(tokens, indent=2))


def wait_for_redirect(path: str) -> dict:
    """Serves one request on the callback port and returns its query parameters."""
    result: dict = {}

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):  # noqa: N802
            url = urllib.parse.urlparse(self.path)
            if url.path != path:
                self.send_response(404)
                self.end_headers()
                return
            result.update({k: v[0] for k, v in urllib.parse.parse_qs(url.query).items()})
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.end_headers()
            self.wfile.write(b"<p>Done. You can close this tab and go back to the terminal.</p>")

        def log_message(self, *args):
            pass

    with http.server.HTTPServer(("localhost", CALLBACK_PORT), Handler) as server:
        while not result:
            server.handle_request()
    return result


def open_browser(url: str, args) -> None:
    print(f"Open this URL if the browser does not:\n{url}", flush=True)
    if not args.no_browser:
        webbrowser.open(url)


def print_token_response(status: int, body) -> None:
    show(f"Token response ({status})", body)
    if isinstance(body, dict):
        if "id_token" in body:
            show("id_token claims", decode_jwt(body["id_token"]))
        if "access_token" in body:
            show("access_token claims", decode_jwt(body["access_token"]))


def login(args) -> None:
    verifier = b64url(secrets.token_bytes(32))
    state = b64url(secrets.token_bytes(16))
    query = {
        "client_id": WEB_CLIENT,
        "redirect_uri": REDIRECT_URI,
        "response_type": "code",
        "scope": args.scope,
        "state": state,
        "nonce": b64url(secrets.token_bytes(16)),
        "code_challenge": b64url(hashlib.sha256(verifier.encode()).digest()),
        "code_challenge_method": "S256",
    }
    if args.prompt:
        query["prompt"] = args.prompt
    # Sent to both endpoints, as MCP clients do.
    resource = {"resource": args.resource} if args.resource else {}
    query.update(resource)
    url = f"{ISSUER}/connect/authorize?{urllib.parse.urlencode(query)}"
    open_browser(url, args)

    callback = wait_for_redirect("/callback")
    if "error" in callback:
        show("Authorization error", callback)
        return
    if callback.get("state") != state:
        sys.exit("State mismatch; the callback did not come from this login.")

    status, body = request(f"{ISSUER}/connect/token", {
        "grant_type": "authorization_code",
        "code": callback["code"],
        "redirect_uri": REDIRECT_URI,
        "client_id": WEB_CLIENT,
        "code_verifier": verifier,
        **resource,
    })
    print_token_response(status, body)
    if status == 200:
        save_tokens(body)


def refresh(args) -> None:
    tokens = load_tokens()
    if "refresh_token" not in tokens:
        sys.exit("No refresh token; log in with the offline_access scope.")
    form = {
        "grant_type": "refresh_token",
        "refresh_token": tokens["refresh_token"],
        "client_id": WEB_CLIENT,
    }
    if args.resource:
        form["resource"] = args.resource
    status, body = request(f"{ISSUER}/connect/token", form)
    print_token_response(status, body)
    if status == 200:
        body["previous_refresh_token"] = tokens["refresh_token"]
        save_tokens(body)


def reuse(_args) -> None:
    tokens = load_tokens()
    if "previous_refresh_token" not in tokens:
        sys.exit("Run `refresh` first so there is a used refresh token to replay.")
    status, body = request(f"{ISSUER}/connect/token", {
        "grant_type": "refresh_token",
        "refresh_token": tokens["previous_refresh_token"],
        "client_id": WEB_CLIENT,
    })
    show(f"Replaying the used refresh token ({status})", body)
    status, body = request(f"{ISSUER}/connect/token", {
        "grant_type": "refresh_token",
        "refresh_token": tokens["refresh_token"],
        "client_id": WEB_CLIENT,
    })
    show(f"Using the newest refresh token after the replay ({status})", body)


def userinfo(_args) -> None:
    status, body = request(f"{ISSUER}/connect/userinfo", token=load_tokens()["access_token"])
    show(f"UserInfo ({status})", body)


def service(args) -> None:
    form = {"grant_type": "client_credentials", "client_id": SERVICE_CLIENT, "client_secret": args.secret}
    if args.scope:
        form["scope"] = args.scope
    if args.resource:
        form["resource"] = args.resource
    print_token_response(*request(f"{ISSUER}/connect/token", form))


def admin(args) -> None:
    status, body = request(
        f"{ISSUER}/connect/token",
        {"grant_type": "client_credentials", "client_id": ADMIN_CLIENT, "client_secret": ADMIN_SECRET, "scope": "sharpid.admin"},
    )
    if not args.method:
        print_token_response(status, body)
        return
    if status != 200:
        show(f"Token response ({status})", body)
        sys.exit(1)
    data = args.body.encode() if args.body else None
    req = urllib.request.Request(f"{ISSUER}{args.path}", data=data, method=args.method.upper())
    req.add_header("Authorization", f"Bearer {body['access_token']}")
    if data:
        req.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(req, context=SSL_CONTEXT) as response:
            status, text = response.status, response.read().decode()
    except urllib.error.HTTPError as error:
        status, text = error.code, error.read().decode()
    show(f"{args.method.upper()} {args.path} ({status})", json.loads(text) if text else "(no content)")


def logout(args) -> None:
    query = {"post_logout_redirect_uri": POST_LOGOUT_URI, "state": b64url(secrets.token_bytes(8))}
    if TOKENS.exists() and "id_token" in (tokens := json.loads(TOKENS.read_text())):
        query["id_token_hint"] = tokens["id_token"]
    url = f"{ISSUER}/connect/endsession?{urllib.parse.urlencode(query)}"
    open_browser(url, args)
    show("Signed out, redirect received", wait_for_redirect("/signed-out"))


def discovery(_args) -> None:
    show("Discovery", request(f"{ISSUER}/.well-known/openid-configuration")[1])
    show("JWKS", request(f"{ISSUER}/.well-known/jwks")[1])


def main() -> None:
    global ISSUER, SSL_CONTEXT
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--no-browser", action="store_true", help="print the URL instead of opening it")
    parser.add_argument("--issuer", default=ISSUER, help=f"the server's issuer URL, {ISSUER} by default")
    parser.add_argument("--ca-file", help="a PEM file of the CA that signed the server's certificate")
    commands = parser.add_subparsers(required=True)

    command = commands.add_parser("login", help="Authorization Code with PKCE as sharpid-web")
    command.add_argument("--scope", default="openid profile email phone offline_access")
    command.add_argument("--prompt", help="for example consent or login")
    command.add_argument("--resource", help="the URL of the API the tokens are for")
    command.set_defaults(run=login)

    command = commands.add_parser("refresh", help="Redeem the saved refresh token")
    command.add_argument("--resource", help="the URL of the API the tokens are for")
    command.set_defaults(run=refresh)

    commands.add_parser("reuse", help="Replay the previous refresh token").set_defaults(run=reuse)
    commands.add_parser("userinfo", help="Call userinfo with the saved access token").set_defaults(run=userinfo)
    commands.add_parser("logout", help="End the session in the browser").set_defaults(run=logout)
    commands.add_parser("discovery", help="Show discovery and JWKS").set_defaults(run=discovery)

    command = commands.add_parser("service", help="Client Credentials as sharpid-service")
    command.add_argument("--scope")
    command.add_argument("--resource", help="the URL of the API the token is for")
    command.add_argument("--secret", default=SERVICE_SECRET)
    command.set_defaults(run=service)

    command = commands.add_parser("admin", help="Get an admin token, or call the Admin API with one")
    command.add_argument("method", nargs="?", help="for example GET or POST; without it the token is printed")
    command.add_argument("path", nargs="?", default="/api/v1/clients")
    command.add_argument("body", nargs="?", help="a JSON request body")
    command.set_defaults(run=admin)

    args = parser.parse_args()
    ISSUER = args.issuer.rstrip("/")
    if args.ca_file:
        SSL_CONTEXT = ssl.create_default_context(cafile=args.ca_file)
    args.run(args)


if __name__ == "__main__":
    main()
