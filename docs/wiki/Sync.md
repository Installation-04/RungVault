# Connected mode and synchronization

The Local edition works fully offline (**Standalone** mode). In **Connected** mode it also keeps a local copy in step with a company server (Server edition). Synchronization is protocol version 2 (the URL prefix stays `/api/sync/v1`; version 2 added review comments, so builds made before it, such as `v0.1.0-rc.1`, must be updated on both sides).

## Principles

- **Never by copying the database file.** Each installation exchanges *changes* through the API: a change log records every create or change; installations push their own and pull the server's.
- **Immutable versions, no "last write wins" on files.** If two installations add a version after the same parent, the server keeps **both**, flags a conflict, leaves the first writer current, and a person picks the current version (`POST /api/conflicts/{id}/resolve`). A second offline version on the same branch extends the same conflict.
- **Idempotent.** Rows keep their UUIDv7 ids; replaying a push is a no-op (`exists`). Each page of changes and each batch of sent changes is committed on its own, so a network cut loses and duplicates nothing; the next run continues.
- **Files are verified.** Blobs travel as SHA-256 content; the receiver recomputes the hash and refuses a mismatch.
- **Access is enforced by the server, also during sync.** Pull only returns rows of customers the account may see; push and blob download outside that scope are refused.

## Screens

![Connection screen](images/13-connection.png)

- **Connection** (Tools menu, administrator, Windows app only: the server is the central side and has no Connection screen): connect, preview, synchronize, offline customers, disconnect.
- **Conflicts (n)** appears in the menu bar when conflicts are open: both versions side by side, download either, make one current.

## Connecting

1. The administrator of the local installation calls `POST /api/connection/connect` (server address, user name and password of a *server* account, device name). The password is used once; the server returns a **device token** (shown once, stored on the server as a hash, stored locally encrypted with the installation's data-protection keys).
2. `POST /api/connection/preview` shows what the first sync would send (counts per kind, bytes, customers whose name already exists on the server, files the server already has). Nothing is sent until you run a sync.
3. `POST /api/connection/sync` pushes then pulls. `PUT /api/connection/scope` keeps only chosen customers offline (empty = everything the account may see). `POST /api/connection/disconnect` forgets the server locally.

An administrator (or the device's owner) revokes a device with `DELETE /api/devices/{id}`: the next call from that installation is refused (`device_revoked`) while its local data stays usable. Devices that have not connected for `RungVault:Sync:DeviceIdleDays` (default 90) are refused (`device_expired`).

## Transport

The server address must be **HTTPS**. Plain HTTP is accepted only for this machine (loopback) or when the connection was explicitly created with `allowInsecure`. To trust an internal certificate authority, set `RungVault:Sync:CaFile` to its PEM file: that CA is accepted for the sync server's certificate chain, host-name mismatches are never accepted.

A client and server that speak different protocol versions get a clear message (`426`, `sync_incompatible`).

## What is synchronized in this version

Created customers, sites, zones, panels, devices, items, **versions** and **device attachments**, plus the files behind them.

**Edits** (renames, device sheet fields, soft deletes, version review state) are synchronized field by field. Each installation remembers what a row looked like when it last agreed with the server (a local, non-backed-up table). When it pushes an edit it sends that starting point; the server then, for every editable field:

- unchanged by the sender: ignored;
- changed by the sender only: applied (needs the same role as the normal screen: write for names and device fields, engineering for deletes and for review transitions, and the review transition table is enforced; a checked-out item cannot be deleted);
- changed on both sides to different values: **the server keeps its value** and a field conflict is opened. A person picks which value wins from the Conflicts screen (`GET /api/metadata-conflicts`, `POST /api/metadata-conflicts/{id}/resolve` with `{"choice":"server"|"incoming"}`). Choosing the incoming value applies the same checks again.

Edits to different fields of the same row never clash. A change the sender's role does not allow is reported as denied and reverted locally at the next pull.

## Large files

Files above 8 MiB travel in pieces. Uploads open a session on the server (`POST /blobs/{sha}/session`), send chunks at explicit offsets (`PATCH /blobs/uploads/{id}?offset=`) and finish with a checksum check (`POST /blobs/uploads/{id}/complete`). After a cut, the next sync asks the server how much it holds and continues from there; abandoned sessions expire after two days. Downloads keep a partial file in the temporary folder and ask only for the missing end (HTTP `Range`); a file that fails its checksum is discarded and fetched again.

## Offline limit

The server refuses a device idle for more than `RungVault:Sync:DeviceIdleDays` (default 90). The connected installation applies the same limit to itself (`RungVault:Sync:MaxOfflineDays`, default 90, `0` turns it off): when its last contact with the server is older, every call except sign-in, the connection screen and health checks answers `423 offline_expired` until a synchronization succeeds or an administrator disconnects. Local data is kept. Connecting counts as contact. An installation that is not connected is never locked. The check relies on the computer's clock, so it is a policy guard and not protection against someone who sets the clock back.

## Not yet (honest list)

- Lock state is not synchronized. Review notifications for state changes that arrive by sync are not sent. Moving a panel to another zone is merged like any field, but restoring a deleted parent does not restore its children automatically.
- Authors from other installations are shown by id only.
- Review comments are synchronized (append-only, authored by the signed-in account of the sending device; no notification is sent for a comment that arrives by sync). Handovers, notifications and review requests stay on the installation where they were made: they address people of one installation (see [Review, handover and comparison](Review-and-handover.md)).
- Same-name customers are reported in the preview, not merged.

## Transfer package (`.rvpack`)

![Transfer package](images/14-package.png)

For installations that never reach a server. **Package** in the menu exports the chosen customers (hierarchy, device sheets, items, every version and attachment, and the files) into one file protected by a password (Argon2id key, AES-256-GCM, same envelope as encrypted backups; at least 8 characters). Share the password through another channel.

Importing replays the rows like a synchronization push: it **only adds**. Rows that already exist are left alone, a version that follows a branch already present on this side opens the usual version conflict, and everything is checked against the importing user's role and customer access. Importing the same package twice changes nothing. Limits: review states, deletions and edits of rows that already exist are not carried (new versions arrive as drafts), and a damaged one-chunk file reads as a wrong password.
