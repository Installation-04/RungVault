# Security

## In place
- Argon2id password hashing (salted, constant-time verification), 10-character minimum, lockout after 5 failures for 5 minutes, failed logins audited.
- Roles (administrator, engineering, technician, read-only) and per-customer access enforced on the server for every request.
- Session cookie: HTTP-only, SameSite=Strict, 8 hours sliding; signing keys persisted in the data folder.
- Append-only, hash-chained audit trail with a verification endpoint; forced unlocks are always audited.
- Content-addressed storage rejects non-hex hashes (no path traversal); uploaded names are reduced to a base file name.
- Versions are immutable; deletion is logical.
- No telemetry; no Internet access needed at runtime; no secrets in the repository.
- The Windows host listens on 127.0.0.1 only.

## Not yet in place (do not expose the server publicly)
HTTPS termination (use a reverse proxy; the cookie is not Secure on plain HTTP), audit protection at database level (only the application enforces append-only; someone with database access can edit rows, which the chain verification then reveals), ZIP-bomb protection (project folders are not implemented yet), encryption of local data at rest (backups can be encrypted), per-device tokens (planned with sync).

Report vulnerabilities as described in [SECURITY.md](../../SECURITY.md).
