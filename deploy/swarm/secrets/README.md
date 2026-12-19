# Secrets

Create one file per secret here before deploying. The files are git-ignored; keep them out of version control.

| File | Content |
|---|---|
| `master_secret` | `openssl rand -hex 32`. Back it up apart from the database: losing it makes personal data unrecoverable |
| `postgres_password` | `openssl rand -hex 32` |
| `database_connection_string` | `Host=postgres;Port=5432;Database=sharpid;Username=sharpid;Password=<postgres_password>` |
| `admin_client_secret` | `openssl rand -hex 32`. Turns on the Admin API |
| `smtp_password` | The SMTP password, used when `SMTP_USERNAME` is set |

```bash
openssl rand -hex 32 > master_secret
openssl rand -hex 32 > postgres_password
printf 'Host=postgres;Port=5432;Database=sharpid;Username=sharpid;Password=%s' "$(cat postgres_password)" > database_connection_string
openssl rand -hex 32 > admin_client_secret
printf '%s' 'your-smtp-password' > smtp_password
```

Swarm rejects empty secrets. To run without the Admin API or SMTP authentication, remove that secret from both lists in `stack.yaml`.

Swarm secrets cannot change in place: to rotate one, create a secret under a new name, point the stack at it and deploy again.
