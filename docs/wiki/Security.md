# Security

## In place
- Argon2id password hashing (salted, constant-time verification), 10-character minimum, lockout after 5 failures for 5 minutes, failed logins audited.
- Roles (administrator, engineering, technician, read-only) and per-customer access enforced on the server for every request.
- Session cookie: HTTP-only, SameSite=Strict, 8 hours sliding; signing keys persisted in the data folder.
- Append-only, hash-chained audit trail with a verification endpoint and a filtered viewer with CSV export; forced unlocks are always audited.

![Audit trail](images/12-audit.png)

- Content-addressed storage rejects non-hex hashes (no path traversal); uploaded names are reduced to a base file name.
- Versions are immutable; deletion is logical.
- No telemetry; no Internet access needed at runtime; no secrets in the repository.
- The Windows host listens on 127.0.0.1 only.

## HTTPS
The application relies on a reverse proxy for TLS; see [HTTPS](HTTPS.md) for the required settings and a ready-made Caddy setup (not yet exercised end to end by CI). Serve the server over HTTPS before exposing it beyond a trusted network.

## Also in place
Device tokens for synchronization (hashed on the server, revocable, limited offline time), password change and administrator reset (other sessions end), per-customer access with out-of-scope data reading as missing, and archive checks for project folders (path, symlink, nesting, ratio and size limits).

## Not yet in place
- Audit protection at database level: only the application enforces append-only. Someone with database access can edit rows, which the chain verification then reveals.
- Encryption of local data at rest (backups and `.rvpack` packages can be encrypted).
- Signed Windows binaries.
- Two-factor sign-in and single sign-on.

Report vulnerabilities as described in [SECURITY.md](../../SECURITY.md).
