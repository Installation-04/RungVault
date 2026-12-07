# RungVault activation service

A small HTTPS service that turns an **activation code** (what a customer gets after paying) into a **signed license** bound to the customer's installation. It is the vendor side of the *Activate online* button in RungVault. Keep it, and its signing key, in your **private** infrastructure.

It is a reference implementation: small, tested, and meant to be adapted. The contract it implements is in `docs/licensing-vendor.md`.

## What it does

- `POST /activate`: the application sends `{ code, installationId, edition, product, version }`; the service answers `{ license }`. A code allows a number of installations (`MaxActivations`); the same installation can always activate again and gets the same license number back.
- `POST /admin/codes` (bearer token): create a code for a plan and a customer. The plain code is shown **once**; only its hash is stored.
- `GET /admin/codes`, `GET /admin/codes/{id}`: codes, how many installations each used, and every activation (installation id, version, IP, time).
- `POST /admin/codes/{id}/revoke` and `/restore`; `GET /admin/revocations`: a signed revocation list of every license issued under a revoked code, to send to installations without Internet.
- `POST /webhooks/purchase`: for the glue between your payment provider and this service. The body `{ orderId, customer, plan }` must carry `X-Signature`, the hex HMAC-SHA256 of the body with `Activation:WebhookSecret`. One code per `orderId`: a retry creates nothing new. Disabled when no secret is set.
- Rate limit of 20 activation requests per minute per address.

The prices and what each plan contains are in the `Plans` section of `appsettings.json`. Edit them; the service picks the plan by name.

## Configuration

Set secrets with environment variables, never in a file in a repository.

| Setting | Meaning |
| --- | --- |
| `Activation__Kid` | Id of the signing key (`k2`...). Must match a key trusted by the application (`ProductInfo.TrustedPublicKeys`). |
| `Activation__PrivateKey` | The private key, base64 (the content of `kN.private.key`), or `Activation__PrivateKeyFile` for a file path. |
| `Activation__AdminToken` | A random value of at least 16 characters (`openssl rand -hex 32`). |
| `Activation__WebhookSecret` | Random value of at least 16 characters shared with your payment glue. Empty disables the webhook. |
| `Activation__DbPath` | SQLite file (default `data/activation.db`; the Docker image uses `/data/activation.db`). Back it up. |
| `Activation__TrustProxy` | `true` only behind a reverse proxy you control (reads `X-Forwarded-For` for the rate limit and the log). |

The service refuses to start without a key, a key id and an admin token.

## Run it

```
export Activation__Kid=k2 Activation__AdminToken=$(openssl rand -hex 32)
export Activation__PrivateKeyFile=$HOME/rungvault-keys/k2.private.key
dotnet run --project tools/RungVault.ActivationService
```

Or with Docker (from the repository root; the image listens on 8080, put a TLS reverse proxy such as Caddy in front of it, because the application only accepts an HTTPS activation address):

```
docker build -f tools/RungVault.ActivationService/Dockerfile -t rungvault-activation .
docker run -d --name activation -p 127.0.0.1:8080:8080 -v activation-data:/data \
  -e Activation__Kid=k2 -e Activation__AdminToken=... -e Activation__PrivateKey=... rungvault-activation
```

The Dockerfile follows the standard pattern but was not built or run during development, and the CI of this repository does not build it: try it once before relying on it.

## Create a code by hand

```
curl -s -X POST https://activation.example.com/admin/codes \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"customer":"Customer A","plan":"pro"}'
# {"code":"7KQ2-M9XD-4TRB-HC6W"}
```

Send the code to the customer. In RungVault they open **License**, type it and click **Activate online**.

## Connect a payment provider

Paddle, Lemon Squeezy and Stripe each send their own webhook format, signed their own way. The simplest robust setup is a few lines of glue (a serverless function or a small script) that verifies the provider's signature, maps the product to a plan name, signs `{ orderId, customer, plan }` with `Activation__WebhookSecret`, calls `/webhooks/purchase`, and e-mails the returned code to the buyer. Keep the e-mail step on your side: the service stores no e-mail addresses.

## Operating notes

- One instance owns the SQLite file (a lock inside the process serializes activations). That is plenty for thousands of customers; do not run two instances on the same file.
- Back up `activation.db` (it holds who activated what) and the private key (separately).
- Watch the activation log: many installations on one code, or many different IPs, usually mean a leaked code. Revoke it, create a new one, and send the revocation list to the installations concerned.
- Rotating the key: see `docs/licensing-vendor.md`. Licenses already issued stay valid as long as the application still trusts their key.
