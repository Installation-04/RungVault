# Review, handover and comparison

## Review flow

Every version has a state: **Draft → In review → Approved → In production**.

| Change | Who |
|---|---|
| Draft → In review | Anyone who can write |
| In review → Draft | The version's author (withdraw), or engineering (send back) |
| In review → Approved | Engineering or administrator |
| Approved → In production | Engineering or administrator |
| Approved / In production → Draft, In production → Approved | Engineering or administrator |

There is no shortcut: a draft cannot go straight to approved or production (the API answers `409 invalid_transition`). Every change is audited.

Engineering and administrators with access to the customer are notified when a review is requested; the author is notified when it is approved, sent back, put in production or commented on. People are never notified of their own actions.

**Comments** on a version are kept for good (no edit, no delete). History tab → *Comments*.

![Comments on a version](images/06-comments.png)

## Notifications

In the application (menu bar, *Notifications*, with the unread count) and, optionally, by e-mail. Messages follow the reader's language in the application; e-mails contain English and French together.

E-mail is **off unless SMTP is configured**; nothing leaves the machine otherwise. A user receives e-mail only if their account has an address. A mail problem never blocks the work.

| Setting | Default | Meaning |
|---|---|---|
| `RungVault:Smtp:Host` | — (off) | SMTP server |
| `RungVault:Smtp:Port` | `587` | |
| `RungVault:Smtp:UseSsl` | `true` | |
| `RungVault:Smtp:User` / `Password` | — | Give the password through an environment variable or a secret, never the repository |
| `RungVault:Smtp:From` | `rungvault@localhost` | Sender address |

## Handover

![Hand over work](images/08-handover.png)

*Hand over…* (toolbar, with a device selected): choose a person who can see this customer, write a note (required), tick the current versions and the photos or documents to include. The recipient is notified and finds it under *Notifications → Handovers received*, where they acknowledge it. The sender sees *Handovers sent*. A handover can only include versions and files of the same device.

## Comparing versions

![Comparison](images/07-compare.png)

History tab → *Compare* on a version. Line-by-line comparison with three lines of context, additions and removals highlighted. Line endings (Windows or Unix) are ignored. Only **text** files can be compared: binary content is refused (`not_text`), and files over 2 MB (`too_large`). Very different files are shown as fully replaced rather than diffed (an upper bound on work and memory). Older single-byte encodings are read as Latin-1.

The comparison is generic text; it does not know any manufacturer's file structure, and no format is parsed or interpreted.

## Not yet

- Review comments synchronize between installations; review states travel as a field of the version. Handovers and notifications are **not** synchronized: they address people of one installation.
- Comparison of structured formats (rungs, tags, parameters) is not done; only text lines.
- No e-mail digest, no per-user notification settings.
