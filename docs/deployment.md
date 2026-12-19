# Deployment

SharpId ships as the image `ghcr.io/seckinpullu/sharpid` for amd64 and arm64. It listens on plain HTTP port 8080 and expects a proxy in front that terminates TLS. Every setting is listed in [configuration.md](configuration.md).

The samples under `deploy/` run it with Docker Compose, Docker Swarm and Kubernetes. Each pins an image version; use a version tag such as `1.0.0` and never `latest`, so an upgrade is always a deliberate change.

## Minimum configuration

```text
Database__Provider=PostgreSql
Database__ConnectionString=Host=db;Database=sharpid;Username=sharpid;Password=...
Encryption__MasterSecret=<openssl rand -hex 32>
Server__Issuer=https://auth.example.com
Proxy__KnownNetworks__0=<the proxy's network, such as 10.0.0.0/24>
```

The first four are required and startup stops without them. `Proxy__KnownNetworks` is required behind a proxy, which is every production setup.

Secrets can come from files in `/run/secrets` instead of environment variables, named after the key: `/run/secrets/Encryption__MasterSecret`. Docker and Swarm secrets mount there, and so do Kubernetes secret volumes mounted at `/run/secrets`. See [How settings are read](configuration.md#how-settings-are-read).

## TLS proxy and forwarded headers

`Server__RequireHttps` is on by default, so the server only accepts requests it sees as HTTPS and issues `__Host-` cookies with the `Secure` flag. Behind a TLS-terminating proxy the server sees plain HTTP and learns the original scheme and client address from `X-Forwarded-Proto` and `X-Forwarded-For`. It reads those headers only from addresses in `Proxy__KnownNetworks`, and from nowhere else, loopback included. Without the setting:

- requests count as HTTP, so OpenID Connect endpoints refuse them and sign-in fails;
- every client shares the proxy's address, so one client can use up the rate limits of all others.

Set it to the network the proxy connects from, as narrow as you can: a Docker network's subnet, or the pod CIDR of a Kubernetes ingress controller. Make sure the proxy overwrites `X-Forwarded-For` from the client instead of appending to it, or that only the proxy can reach port 8080. Caddy, Traefik and ingress-nginx do this by default.

`Server__Issuer` fixes the host in discovery and email links, so the `Host` header the proxy sends does not matter.

## Pulling the image

While the image is private, log in to GHCR with a personal access token that has the `read:packages` scope:

```bash
echo "$GHCR_TOKEN" | docker login ghcr.io -u <github-user> --password-stdin
```

On Swarm, deploy with `--with-registry-auth` so the nodes get the credentials. On Kubernetes, create a pull secret and uncomment `imagePullSecrets` in `deploy/kubernetes/base/deployment.yaml`:

```bash
kubectl create secret docker-registry ghcr -n sharpid \
  --docker-server=ghcr.io --docker-username=<github-user> --docker-password="$GHCR_TOKEN"
```

## Operating

### Replicas and the cache

Any number of replicas can run against one database: keys, Data Protection, leases and lockout live there. With more than one replica set `Cache__Provider=Redis`. With `Memory`, each replica caches clients and scopes on its own, so after a change through the Admin API another replica can show the old display name or consent type for up to `Cache__EntryLifetime` (5 minutes by default). Rate limit counters are per replica in both cases.

### Health checks

`/health/live` answers while the process runs. `/health/ready` answers 200 once the database is reachable, migrations are applied and the server keys are loaded.

The image has a `HEALTHCHECK` on `/health/ready` that Docker, Compose and Swarm use: 60 seconds to start, then a check every 15 seconds, unhealthy after 4 failures. A database outage of about a minute therefore makes Swarm replace the container ([ADR-0011](adr/0011-self-probe-health-check.md)). Kubernetes ignores it and uses the probes in the sample.

### The master secret

`Encryption__MasterSecret` encrypts personal data, server keys and Data Protection keys. Losing it makes that data unrecoverable, and a database backup is useless without it. Back it up somewhere other than the database backups, such as a password manager or a secrets vault, before the first start.

### Upgrades

1. Read the release notes.
2. Back up the database. With `Database__AutoMigrate` on, the default, the first replica of the new version applies migrations at startup, and migrations are not rolled back by deploying the old version.
3. Change the pinned version and deploy. Swarm and Kubernetes replace replicas one at a time and wait for `/health/ready`.

### Base image patches

The image is built on `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra`. Security fixes of the base image and the .NET runtime reach you only through a new SharpId patch release, so watch the releases and keep up with patch versions.

## Docker Compose

`deploy/compose` runs SharpId behind Caddy with PostgreSQL and Redis on one host. Caddy gets certificates automatically: from its internal CA for `localhost`, and from Let's Encrypt for a public domain whose DNS points at the host, which needs ports 80 and 443 reachable from the internet.

1. Copy the sample and create its settings:

   ```bash
   cd deploy/compose
   cp .env.example .env
   ```

2. Edit `.env`: set `SHARPID_HOST`, and fill in `POSTGRES_PASSWORD` and `SHARPID_MASTER_SECRET`, which are empty, with `openssl rand -hex 32`; Compose refuses to start without them. Set `SHARPID_ADMIN_CLIENT_SECRET` the same way to turn on the Admin API. Back up the master secret.
3. Start it:

   ```bash
   docker compose up -d
   docker compose ps
   ```

   `up` waits until SharpId is healthy, then starts Caddy.
4. Check it:

   ```bash
   curl https://auth.example.com/health/ready
   curl https://auth.example.com/.well-known/openid-configuration
   ```

   With `SHARPID_HOST=localhost`, trust Caddy's root first, or pass it to curl:

   ```bash
   docker compose cp caddy:/data/caddy/pki/authorities/local/root.crt ./caddy-root.crt
   curl --cacert caddy-root.crt https://localhost/health/ready
   ```

Email goes to Mailpit by default, whose inbox is at `http://127.0.0.1:8025` on the host only. For real delivery, remove `COMPOSE_PROFILES=mailpit` from `.env` and set `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY` (`StartTls` or `SslOnConnect`), `SMTP_USERNAME`, `SMTP_PASSWORD` and `SHARPID_EMAIL_FROM` for your mail server, then `docker compose up -d` again.

The Compose network uses the fixed subnet `SHARPID_SUBNET`, which is also `Proxy__KnownNetworks__0`. Change it in `.env` only if it overlaps a network you use. The project is named `sharpid-compose`, so it never shares volumes with the repository's development compose file.

Back up the `sharpid-compose_postgres-data` volume, or run `pg_dump` against the `postgres` service:

```bash
docker compose exec postgres pg_dump -U sharpid sharpid > sharpid.sql
```

## Docker Swarm

`deploy/swarm/stack.yaml` runs 2 SharpId replicas behind Caddy, with one PostgreSQL and one Redis. Secrets are Docker secrets mounted in `/run/secrets` under their setting's key. SMTP goes to an external server.

- Caddy publishes ports 80 and 443 in host mode. The routing mesh would replace client addresses with its own, and the rate limits depend on them. Run Caddy on the node your DNS points at.
- SharpId updates one replica at a time and starts the new one first. A replica counts only once it is healthy, so the update waits for `/health/ready`, and a failed update rolls back.
- Caddy keeps its certificates in a local volume, so it is pinned to the node labelled `sharpid.caddy=true`. PostgreSQL keeps its data in a local volume too, pinned to the node labelled `sharpid.postgres=true`.
- The overlay network is encrypted with IPsec, since SharpId's traffic to PostgreSQL and Redis and Caddy's traffic to SharpId cross nodes. It costs a little throughput and needs ESP (IP protocol 50) open between the nodes.

1. Label the node your DNS points at for Caddy, and the database node, which can be the same:

   ```bash
   docker node update --label-add sharpid.caddy=true <node>
   docker node update --label-add sharpid.postgres=true <node>
   ```

2. Create the settings and the secret files, as `secrets/README.md` shows:

   ```bash
   cd deploy/swarm
   cp .env.example .env
   ```

   Edit `.env` for your host name and SMTP server, and back up the master secret.
3. Deploy:

   ```bash
   set -a && . ./.env && set +a
   docker stack deploy --with-registry-auth -c stack.yaml sharpid-swarm
   docker service ls
   ```

4. Check that both replicas are healthy and that the server answers through Caddy:

   ```bash
   docker service ps sharpid-swarm_sharpid
   curl https://auth.example.com/health/ready
   ```

To upgrade, change `SHARPID_VERSION` in `.env` and run the deploy command again.

Swarm secrets and configs cannot change in place. To rotate a secret, add it under a new name in `stack.yaml`, point the service at it and deploy again. To change the `Caddyfile`, give the config a new name first, such as `caddyfile_v2` in both the `configs` list and the Caddy service, then deploy; deploying an edited file under the old name fails.

## Kubernetes

`deploy/kubernetes` is a Kustomize setup. `base` runs SharpId alone: point it at a PostgreSQL or SQL Server you run yourself. `overlays/kind` adds a single-replica PostgreSQL and Redis for trying it on a local [kind](https://kind.sigs.k8s.io) cluster, not for production.

The base has a namespace, a Deployment with 2 replicas, a Service, an Ingress for ingress-nginx, a PodDisruptionBudget, a ConfigMap from `config.properties` and a Secret from `secret.env`. The pods run as non-root with a read-only root file system, an `emptyDir` on `/tmp`, no capabilities and the `RuntimeDefault` seccomp profile. The startup and readiness probes use `/health/ready` and the liveness probe `/health/live`.

Run these steps from the repository root.

1. Create the secret settings:

   ```bash
   cp deploy/kubernetes/base/secret.env.example deploy/kubernetes/base/secret.env
   ```

   Fill in `Database__ConnectionString`, `Encryption__MasterSecret` (`openssl rand -hex 32`) and `Bootstrap__AdminClientSecret`. `secret.env` is git-ignored; keep it out of version control and back up the master secret.
2. Edit `deploy/kubernetes/base/config.properties`: `Server__Issuer`, `Proxy__KnownNetworks__0`, the database provider, the cache and email. Edit the host in `deploy/kubernetes/base/ingress.yaml` to match the issuer.
3. Set `Proxy__KnownNetworks__0` to the addresses the ingress controller's pods connect from. Find the controller's pod address and the CIDR that contains it:

   ```bash
   kubectl get pods -n ingress-nginx -o wide
   kubectl get nodes -o jsonpath='{.items[*].spec.podCIDR}'
   ```

   The sample uses `10.244.0.0/16`, the pod CIDR of kind and flannel. If the controller runs with `hostNetwork`, use the node addresses instead.

   A pod CIDR trusts every pod in the cluster, not just the ingress controller: any pod that reaches port 8080 can send its own `X-Forwarded-For` and `X-Forwarded-Proto`, pose as any client address and slip past the per-IP rate limits. Add a NetworkPolicy that lets only the ingress controller's namespace reach the SharpId pods on port 8080, or narrow the range to the controller's pods if your CNI gives them a fixed pool.
4. Render, check and apply:

   ```bash
   kubectl kustomize deploy/kubernetes/base
   kubectl apply -k deploy/kubernetes/base
   kubectl -n sharpid rollout status deployment/sharpid
   ```

5. For TLS, either let cert-manager create the `sharpid-tls` secret by uncommenting the annotation in `ingress.yaml` and applying again, or create it yourself:

   ```bash
   kubectl create secret tls sharpid-tls -n sharpid --cert=tls.crt --key=tls.key
   ```

   Until the secret exists, ingress-nginx serves its own fake certificate.

For a private image, create the `ghcr` pull secret ([Pulling the image](#pulling-the-image)) and uncomment `imagePullSecrets` in `deployment.yaml`. To upgrade, change `newTag` in `base/kustomization.yaml` and apply again. Changing `config.properties` or `secret.env` also rolls the pods, since the generated names carry a hash of the content.

### Trying it on kind

The kind overlay adds a single-replica PostgreSQL and Redis to the base and keeps its issuer, `https://auth.example.com`. Run the steps from the repository root; they need Docker, [kind](https://kind.sigs.k8s.io) and kubectl.

1. Create a cluster whose node publishes ports 80 and 443 on the host and carries the `ingress-ready=true` label that ingress-nginx for kind schedules on:

   ```bash
   kind create cluster --name sharpid --config deploy/kubernetes/overlays/kind/cluster.yaml
   ```

2. Install ingress-nginx for kind and wait for it:

   ```bash
   kubectl apply -f https://kind.sigs.k8s.io/examples/ingress/deploy-ingress-nginx.yaml
   kubectl wait -n ingress-nginx --for=condition=ready pod \
     --selector=app.kubernetes.io/component=controller --timeout=120s
   ```

   Its controller pod gets an address from `10.244.0.0/16`, which `config.properties` already trusts.
3. Put the image into the cluster's node, after `docker pull` or a local `docker build -t ghcr.io/seckinpullu/sharpid:1.0.0 .`:

   ```bash
   kind load docker-image ghcr.io/seckinpullu/sharpid:1.0.0 --name sharpid
   ```

4. Create the secret settings. Both files take the same database password:

   ```bash
   cp deploy/kubernetes/base/secret.env.example deploy/kubernetes/base/secret.env
   cp deploy/kubernetes/overlays/kind/secret.env.example deploy/kubernetes/overlays/kind/secret.env
   ```

   In `base/secret.env` set `Database__ConnectionString=Host=postgres;Port=5432;Database=sharpid;Username=sharpid;Password=<password>`, `Encryption__MasterSecret` from `openssl rand -hex 32` and `Bootstrap__AdminClientSecret`. In `overlays/kind/secret.env` set `POSTGRES_PASSWORD=<password>`.
5. Make the issuer's host name reach the cluster, by adding this line to `/etc/hosts`:

   ```text
   127.0.0.1 auth.example.com
   ```

   To use another name, change `Server__Issuer` in `config.properties` and the host in `ingress.yaml` together.
6. Apply the overlay and wait:

   ```bash
   kubectl apply -k deploy/kubernetes/overlays/kind
   kubectl -n sharpid rollout status deployment/sharpid
   ```

7. Create a certificate the tools can verify. Until it exists ingress-nginx serves its fake certificate, which only `curl -k` accepts; the ingress picks the secret up without a restart:

   ```bash
   openssl req -x509 -newkey rsa:2048 -nodes -days 30 -subj "/CN=auth.example.com" \
     -addext "subjectAltName=DNS:auth.example.com" -keyout tls.key -out tls.crt
   kubectl create secret tls sharpid-tls -n sharpid --cert=tls.crt --key=tls.key
   ```

8. Check it through the ingress:

   ```bash
   curl --cacert tls.crt https://auth.example.com/health/ready
   python dev/oidc.py --issuer https://auth.example.com --ca-file tls.crt discovery
   ```

   `discovery` works against any deployment. The other `dev/oidc.py` commands use the clients and secrets that `docker-compose.dev.yml` declares, which the overlay does not create.

Delete the cluster with `kind delete cluster --name sharpid`, and remove the `/etc/hosts` line and the certificate files.
