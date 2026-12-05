# Security

## In place
- Content-addressed storage rejects non-hex hashes (no path traversal); uploaded names are reduced to a base file name.
- Versions are immutable; deletion is logical.
- No telemetry; no Internet access needed at runtime; no secrets in the repository.
- The Windows host listens on 127.0.0.1 only.

## Not yet in place (do not expose the server publicly)
Authentication, roles and per-customer access, audit trail, ZIP-bomb protection (project folders are not implemented yet), HTTPS configuration, encryption of local data.

Report vulnerabilities as described in [SECURITY.md](../../SECURITY.md).
