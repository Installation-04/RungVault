# HTTPS

RungVault speaks plain HTTP and expects a reverse proxy to provide TLS whenever it is reachable beyond a trusted machine. The Windows edition listens on the local machine only and needs none of this.

## Why it matters

Sign-in sends the password and every action carries a session cookie. On plain HTTP both can be read by anyone on the path. The synchronization client also refuses a non-HTTPS server address (except this machine), so a connected installation needs HTTPS on the server anyway.

## The two things the application needs

1. **A proxy that terminates TLS** and forwards to the application's port (**8741** by default; 8080 inside the Docker network).
2. **Forwarded headers enabled**, so the application knows the original request was HTTPS and marks the session cookie `Secure`. In Docker, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`; outside Docker, set `ForwardedHeaders_Enabled=true` in the environment. The proxy must send `X-Forwarded-Proto` (Caddy, nginx and Traefik can).

Only turn the setting on when the application is reachable **only** through that proxy. With it on, the application believes whatever `X-Forwarded-*` headers arrive; a client that could reach the port directly could lie about its address. Without the setting a stray header is ignored (this is tested).

## Ready-made setup with Caddy (automatic certificates)

The repository ships `docker-compose.https.yml` and `deploy/Caddyfile`:

```
# .env
DB_PASSWORD=...
RUNGVAULT_HOST=vault.example.com

docker compose -f docker-compose.yml -f docker-compose.https.yml up -d
```

The server is then reachable on ports 80 and 443 only; Caddy obtains and renews a certificate for `RUNGVAULT_HOST` (the name must resolve to this machine and port 80/443 must be reachable from the Internet for the public certificate challenge). Requires Docker Compose 2.24 or newer.

This setup has not been run end to end by the project's CI; try it on a test machine first.

### A name that only exists inside your network

Uncomment `tls internal` in `deploy/Caddyfile`: Caddy then issues from its own local authority. Browsers will warn until the authority's root certificate (found in the `caddy_data` volume, `pki/authorities/local/root.crt`) is installed on each computer. For connected Windows installations, give the same file to **Connection → internal certificate authority** so synchronization trusts it.

## Other proxies

Any proxy works if it terminates TLS, sets `X-Forwarded-Proto`, does not limit request bodies below your largest file (uploads can be large; resumable uploads send chunks of a few MiB), and allows time for long transfers. nginx needs `client_max_body_size` raised, and `proxy_set_header X-Forwarded-Proto $scheme;`.

## Checklist

- The page loads over `https://` and the application is not reachable on its own port from outside.
- The browser's developer tools show the `rungvault.session` cookie as `Secure` and `HttpOnly`.
- A connected installation reaches the server (Connection → Connect) without the "insecure" option.
