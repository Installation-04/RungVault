# Licensing: vendor guide

This document is for the vendor (the person who sells licenses). It is not published in the wiki. Customer-facing explanations are in `docs/wiki/Licensing.md`.

## How it works

A license is a JSON file (`.rvlic`) holding a payload and an ECDSA P-256 signature over its exact bytes. The application ships the **public** keys (`ProductInfo.TrustedPublicKeys`) and verifies licenses offline. The **private** key is the only thing that can create a valid license: it never goes in this repository.

Rules in code: `src/RungVault.Domain/Licensing/LicensePolicy.cs` (states, grace, Community, trial), `LicenseFile.cs` (format and signature), `src/RungVault.Api/LicenseGate.cs` (enforcement). Constants to adjust for your business: `LicensePolicy.TrialDays`, `GraceDays`, `RenewalNoticeDays`, `Community` (ceilings).

## The signing key

A first key pair (`k1`) was created during development: its public half is already in `ProductInfo.TrustedPublicKeys`. The private half, `k1.private.key`, was generated inside an AI-assisted development session, so **treat it as a draft key**: before the first sale, create your own key on your own computer with

```
dotnet run --project tools/RungVault.LicenseTool -- keygen --kid k2 --out ~/rungvault-keys
```

add the printed line next to `k1`, release, sign every license with `k2`, then delete `k1` from `ProductInfo.TrustedPublicKeys` in the following release (see "Rotate the key"). Back the private key up at least twice (password manager, offline copy). If it is lost, no new license can be issued for builds that trust only that key.

Also set `ProductInfo.ReleaseDate` (and `ProductInfo.Version`) at every release.

## Issue a license

```
rungvault-license sign --key k1.private.key --kid k1 --customer "Customer A" \
  --tier Pro --modules connected --users 10 --clients 5 --devices 200 --concurrent 5 \
  --maintenance-until 2027-12-31 --out customer-a.rvlic
```

- `--concurrent N` sets floating seats (people signed in at once on a server); omit for no limit. Seats are held in memory, so they reset on a restart.
- Perpetual: no `--expires`; add `--maintenance-until` for the paid update period.
- Subscription: `--kind subscription --expires 2027-12-31`.
- Trial license: `--kind trial --expires <date>`.
- Edition: `--edition local|server|any` (default any).
- An omitted limit means unlimited.
- The license number (`--id`) is a UUID by default: record it with the order, it is what you revoke.

### Bound to an installation (offline activation)

The customer sends `rungvault-activation-request.json` (from `GET /api/license/request`). Then:

```
rungvault-license activate --request rungvault-activation-request.json --key k1.private.key --kid k1 \
  --customer "Customer A" --modules connected --users 10 --out customer-a-bound.rvlic
```

### Revoke

```
rungvault-license revoke --key k1.private.key --kid k1 --ids <license-id>,<license-id> --out revoked.rvrev
```

Send `revoked.rvrev` to the customers concerned (the lists are cumulative). Online installations learn nothing by themselves: RungVault never calls home.

### Check a file

`rungvault-license inspect file.rvlic` prints the payload (it does not verify the signature; the application does).

## Online activation (optional)

A ready-made service implementing this contract is in `tools/RungVault.ActivationService` (codes, plans, activation limits, logs, revocation list, purchase webhook, Dockerfile): see its README. You can use it as is or adapt it to your site.

Offline files always work. If you also want the **Activate online** button, run an HTTPS endpoint and set its address in `ProductInfo.ActivationUrl` (or per installation with the setting `RungVault:License:ActivationUrl`). Contract:

```
POST <ActivationUrl>
Content-Type: application/json

{ "code": "ABCD-1234", "installationId": "<32 hex>", "edition": "server|local", "product": "RungVault", "version": "0.1.0" }
```

- Success: HTTP 200 with `{ "license": "<the full text of a .rvlic file>" }`. Sign it with `LicenseCodec.Sign`, with `InstallationId` set to the received identifier so that it is bound.
- Refusal: any non-2xx status, optionally with `{ "message": "..." }`.
- The application sends nothing else: no user names, no customer data. It calls the service only when an administrator clicks the button, and refuses a non-HTTPS address outside development.
- Your service decides what a code is worth: one code, one installation (re-activation after a reinstall can be allowed a few times), expiry, seats. It can issue a replacement license for the same code.
- Log the code, the installation identifier, the IP and the time. That is also how you notice a leaked code.

## The sales site (outside this repository)

Keep the site and the signing service in a **separate private repository**. Flow: payment (a merchant of record such as Paddle or Lemon Squeezy handles the sales taxes; Stripe Checkout + Stripe Tax is the alternative) → webhook → the service builds the payload, signs it with the private key (kept in a secrets vault or a key-management service, never on the web server's disk) → the `.rvlic` is e-mailed and shown in the customer's account. The signing logic is `LicenseCodec.Sign`; the tool shows how to call it.

## Rotate the key

Generate `k2`, add its public key next to `k1`, release, sign new licenses with `k2`. Keep `k1` until every license signed with it has ended. Licenses signed with a removed key are refused ("unknown key").

## Limits of the protection

- The source code is published under the GNU AGPL v3, so anyone can build a copy without the checks. What a license key sells is the official build, updates, support and a commercial license without the AGPL obligations (see `NOTICE`). Say so plainly to customers.
- The application is .NET and can be decompiled: a determined person can remove the check. The system keeps honest customers honest and gives you contracts, support and upgrades to sell; it is not copy protection. Do not spend effort on obfuscation.
- The evaluation start is a file in the data directory: deleting it restarts the trial. That is accepted.
- Settings can add extra trusted keys only in the Development environment (tests); in production only the compiled keys count.
- The Docker image and releases are separate from the license: anyone with the files can run them: without a license the numbers are not limited, and only connected mode is closed after the evaluation.
