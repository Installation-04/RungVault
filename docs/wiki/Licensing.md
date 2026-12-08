# Licensing

The RungVault source code is free software under the GNU AGPL v3 (see [About](About.md)). The license keys described here are how the project sells **official builds, updates and support**: the application enforces its limits (evaluation, Community ceilings, modules) and a license key lifts them. Because the source is open, anyone who builds their own copy can change those checks; the key system is not copy protection, and the AGPL, not the key, is what governs your right to use and modify the code. This page explains what a license does, what happens without one, and how to activate one, including on a computer without Internet.

## What you can always do

Whatever the license state, **nothing is hidden or deleted**. You can always read, download, export, back up and restore your data, and sign in. A missing, expired or refused license only limits what you can **create**.

## States

| State | When | What applies |
| --- | --- | --- |
| Evaluation | The first 30 days after the first start, without a license | Everything is unlocked, with no limits |
| Licensed | A valid license is installed | The limits and modules of the license |
| Grace period | The license ended less than 30 days ago | Same as Licensed; the application asks you to renew |
| Community | No license after the evaluation, or the license ended more than 30 days ago | No limit on users, customers or devices; no connected mode |

The banner under the menu bar tells you where you are, and when the license is about to end (from 60 days before).

## What a license sets

- **Edition**: Windows app, Server, or both.
- **Limits**: active users, customers and devices. Reaching a limit stops creating more of that kind; existing data is untouched, and removing or deactivating one frees a place.
- **Simultaneous sign-ins (floating)**: a license can also limit how many people are signed in to a server at the same time. A seat is taken at sign-in and freed at sign-out or after 15 minutes without activity. Administrators are never refused a seat, so the license can always be fixed. Synchronizing devices and the Windows app do not use seats.
- **Modules**: *Connected mode and packages* (connecting to a company server, the synchronization API of a server, and importing a transfer package). Exporting a package is never restricted.
- **Validity**: perpetual, or a subscription with an end date.
- **Maintenance**: a perpetual license can include updates until a date. A version released after that date needs a renewed maintenance; the earlier versions keep working.

Limits apply to what people create in the application. Data that arrives through synchronization or a package is not refused.

## Activate a license

The web interface no longer has a License window: it does not show license banners or limits. A license is imported through the API, as an administrator:

```bash
# sign in first (cookie jar), then send the content of the .rvlic file
curl -c jar -H 'content-type: application/json' -d '{"username":"admin","password":"..."}' http://localhost:8741/api/login
curl -b jar -H 'content-type: application/json' -d "$(jq -Rs '{text: .}' license.rvlic)" http://localhost:8741/api/license
```

The application checks the file on the spot, with no Internet connection. `GET /api/license` shows the state, the limits and the installation identifier; `DELETE /api/license` removes it; `POST /api/license/activate` (`{"code": "..."}`) activates online.

The file is checked against public keys inside the application: only the vendor can issue a valid one, and a file that was altered is refused with a clear message.

### Online or by file

Activation works both ways; choose what suits the computer:

- **Online**, when your vendor offers it: send the **activation code** from your purchase to `POST /api/license/activate`. The application sends the code, the installation identifier, the edition and the version to your vendor's activation service, and nothing else (no user names, no customer data). It then installs the license it gets back. The button appears only when the application is set up with an activation address, and nothing is sent unless you click it.
- **By file**, on any computer, with no Internet connection: import a license file, or use the activation request described below.

### Bound to one installation, or on a computer without Internet

Some licenses are bound to one installation. To get one:

1. In **License**, click **Download an activation request** and send the file to your vendor, from any computer. The file holds the installation identifier, the edition and the version; it holds no user name or customer data.
2. Import the license file you receive in return.

A license bound to an installation does not work on another one. After a reinstall or a move to another server, ask your vendor for a replacement.

### Revoked licenses

On installations without Internet, a vendor can send a signed **revocation list**. Import it in **License**: the listed licenses stop applying, and cannot be imported again.

## Where the files are

The license, the installation identifier and the evaluation start live in the `license` folder of the data directory (`RungVault:License:Dir` to change it). They are not part of backups and a restore does not change them.

## Privacy

RungVault never contacts the vendor to check a license, and sends no telemetry. All checks are local. The only network call about licensing is **Activate online**, made when an administrator clicks it.

## Not delivered yet

- Seats shared across several servers (seats are counted per server, in memory).
- Per-feature modules beyond *Connected mode and packages*.
