# Licensing: vendor guide

This document is for the vendor (the person who sells licenses). It is not published in the wiki. Customer-facing explanations are in `docs/wiki/Licensing.md`.

## How it works

A license is a JSON file (`.rvlic`) holding a payload and an ECDSA P-256 signature over its exact bytes. The application ships the **public** keys (`ProductInfo.TrustedPublicKeys`) and verifies licenses offline. The **private** key is the only thing that can create a valid license: it never goes in this repository.

Rules in code: `src/RungVault.Domain/Licensing/LicensePolicy.cs` (states, grace, Community ceilings, trial), `LicenseFile.cs` (format and signature), `src/RungVault.Api/LicenseGate.cs` (enforcement). Constants to adjust for your business: `LicensePolicy.TrialDays`, `GraceDays`, `RenewalNoticeDays`, `Community` (ceilings).

## Before the first sale

1. Create the signing key on a trusted computer:

   ```
   dotnet run --project tools/RungVault.LicenseTool -- keygen --kid k1 --out ~/rungvault-keys
   ```

   Back up `k1.private.key` in a password manager or a vault, at least twice. If it is lost, no new license can be issued for builds that trust only this key.
2. Paste the printed line in `ProductInfo.TrustedPublicKeys` and release a version. Until a key is there, **every license file is refused**.
3. Set `ProductInfo.ReleaseDate` (and `ProductInfo.Version`) at every release.

## Issue a license

```
rungvault-license sign --key k1.private.key --kid k1 --customer "Customer A" \
  --tier Pro --modules connected --users 10 --clients 5 --devices 200 \
  --maintenance-until 2027-12-31 --out customer-a.rvlic
```

- Perpetual: no `--expires`; add `--maintenance-until` for the paid update period.
- Subscription: `--kind subscription --expires 2027-12-31`.
- Trial license: `--kind trial --expires <date>`.
- Edition: `--edition local|server|any` (default any).
- An omitted limit means unlimited.
- The license number (`--id`) is a UUID by default: record it with the order, it is what you revoke.

### Bound to an installation (offline activation)

The customer sends `rungvault-activation-request.json` (from the License window). Then:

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

## The sales site (outside this repository)

Keep the site and the signing service in a **separate private repository**. Flow: payment (a merchant of record such as Paddle or Lemon Squeezy handles the sales taxes; Stripe Checkout + Stripe Tax is the alternative) → webhook → the service builds the payload, signs it with the private key (kept in a secrets vault or a key-management service, never on the web server's disk) → the `.rvlic` is e-mailed and shown in the customer's account. The signing logic is `LicenseCodec.Sign`; the tool shows how to call it.

## Rotate the key

Generate `k2`, add its public key next to `k1`, release, sign new licenses with `k2`. Keep `k1` until every license signed with it has ended. Licenses signed with a removed key are refused ("unknown key").

## Limits of the protection

- The application is .NET and can be decompiled: a determined person can remove the check. The system keeps honest customers honest and gives you contracts, support and upgrades to sell; it is not copy protection. Do not spend effort on obfuscation.
- The evaluation start is a file in the data directory: deleting it restarts the trial. That is accepted.
- Settings can add extra trusted keys only in the Development environment (tests); in production only the compiled keys count.
- The Docker image and releases are separate from the license: anyone with the files can run them under the Community ceilings or the evaluation.
