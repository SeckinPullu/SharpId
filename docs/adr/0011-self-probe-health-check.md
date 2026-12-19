# Probe health with the server's own binary, on /health/ready

The runtime image is chiseled: it has no shell, curl or wget, so a `HEALTHCHECK` cannot call the health endpoint the usual way. Copying a static curl or wget into the image would add a binary we have to patch and scan ourselves, outside the base image's update stream. Instead `dotnet SharpId.Api.dll health ready|live` sends one GET to `http://127.0.0.1:8080/health/<check>` with a 2 second timeout and exits 0, 1, or 2 for a bad argument. It runs before the host is built, so it needs no configuration and starts in well under a second.

The image checks `ready`, not `live`. Swarm routes to a task and moves a rolling update on only once the task is healthy, so a replica must not count as healthy before migrations ran and the server keys loaded; with `live` a `start-first` update would retire a working replica for one that answers 503. Compose's `service_healthy` gets the same meaning.

## Consequences

- A database outage of about a minute (4 failed checks 15 seconds apart) marks the container unhealthy. Swarm then replaces it, and the new task stays unhealthy until the database is back. That is accepted: the server cannot answer without its database either.
- Kubernetes ignores `HEALTHCHECK` and uses its own probes: `/health/ready` for startup and readiness, `/health/live` for liveness, so a database outage there removes pods from the Service without restarting them.
- Each check starts a `dotnet` process, which costs more memory and CPU than curl for the moment it runs.
- The probe assumes port 8080. Changing `ASPNETCORE_HTTP_PORTS` breaks the image health check.
