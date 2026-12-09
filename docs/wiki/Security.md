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

## Two-step verification
Each person can turn on a second factor in the application (**Two-step** at the top right): an authenticator app computes a 6-digit code (TOTP, RFC 6238) from a secret kept on the server (protected at rest with the installation's keys). Sign-in then asks for the code; a code is accepted once, and wrong codes count toward the same lockout as wrong passwords. An administrator can remove the second factor of someone who lost their phone (**Users > Reset two-step**); the person's open sessions end. A device registered for connected mode with an account that uses two-step enters the code on the Connection screen once.

## Directory sign-in (LDAP / Active Directory)
Set `RungVault:Ldap:Host` and `RungVault:Ldap:UserDnTemplate` to let people sign in with their directory account. The application only **reads** the directory (a bind and an optional search); it never writes to it.

| Setting | Meaning |
| --- | --- |
| `Host`, `Port` | Directory server; the port defaults to 636 (`ldaps`) or 389 |
| `Security` | `ldaps` (default), `starttls` or `none` (clear text: only on a test network) |
| `UserDnTemplate` | How to build the name to bind with from what the person types: `{0}@example.test` (Active Directory, user principal name) or `uid={0},ou=people,dc=example,dc=test` |
| `SearchBase`, `SearchFilter` | Optional lookup after the bind to read the display name, the e-mail and the groups (`memberOf`); the filter defaults to `(\|(sAMAccountName={0})(userPrincipalName={0})(uid={0}))` |
| `AdminGroup`, `EngineeringGroup`, `TechnicianGroup` | Group names (distinguished names) that give a role; the highest match wins |
| `DefaultRole` | Role of someone in none of these groups: `ReadOnly` (default), `Technician`, `Engineering`, `Admin`, or `None` to refuse them |

The first successful sign-in creates the person's account; the role follows the groups at every sign-in. Customer access is still given by an administrator in **Users**. Accounts created in the application keep their own password, so a local administrator remains available if the directory is down. An empty password is never sent to the directory.

Environment variable form: `RungVault__Ldap__Host=ldap.example.test`.

**Test the settings:** in **Users**, **Test the directory** walks through connection, secure channel, sign-in, lookup and role, and shows which step fails (leave the name and password empty to test only the connection). It reads only and never shows or keeps the password.

**What was tested against a real directory:** the directory client is run against an OpenLDAP server in the automated tests (clear text on a local port: good and wrong passwords, unknown names, empty password, special characters, groups read from `memberOf`, role mapping, unreachable server). Not yet tested against a real Active Directory, nor over LDAPS or STARTTLS with a company certificate: try **Test the directory** with your own settings first.

## Access limited to some sites
An administrator gives a person access to a customer in **Users**; for a customer with several sites, **All sites** can be narrowed to **Some sites only**. A person limited this way sees only those sites and everything below them (devices, programs, versions, photos, reports, search, inventory and compliance); anything else reads as missing. Whole-customer features (connected-mode synchronization and transfer packages) are not available for a customer a person sees only in part. A site that person creates stays visible to them.

## Also in place
Device tokens for synchronization (hashed on the server, revocable, limited offline time), password change and administrator reset (other sessions end), per-customer access with out-of-scope data reading as missing, and archive checks for project folders (path, symlink, nesting, ratio and size limits).

## Not yet in place
- Audit protection at database level: only the application enforces append-only. Someone with database access can edit rows, which the chain verification then reveals.
- Encryption of local data at rest (backups and `.rvpack` packages can be encrypted).
- Signed Windows binaries.
- Single sign-on (browser-based, SAML or OpenID Connect).

Report vulnerabilities as described in [SECURITY.md](../../SECURITY.md).
