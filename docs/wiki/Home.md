# RungVault wiki

![RungVault main window](images/02-main-history.png)

RungVault is a self-hosted vault for industrial automation backups (PLCs, HMIs, drives, managed switches). This wiki documents what is **actually delivered** in the current version; planned features are marked as such.

| Page | Content |
| --- | --- |
| [About](About.md) | What RungVault is and is not, status and license |
| [Installation](Installation.md) | Run the Server edition (Docker, or a Linux host or LXC container with the install wizard) or the Windows app, or from source |
| [User guide](User-guide.md) | A tour of the application, with screenshots |
| [Licensing](Licensing.md) | Evaluation, license states, limits, activation (also offline) |
| [Backup and restore](Backup-and-restore.md) | Archives, encryption, restore, schedule |
| [Concepts](Concepts.md) | Hierarchy, versions, states, deduplication |
| [Configuration](Configuration.md) | Settings and data locations |
| [API reference](API.md) | REST endpoints |
| [File formats](File-formats.md) | The format registry |
| [Architecture](Architecture.md) | Code layout and design decisions |
| [Security](Security.md) | Current protections and what is not there yet |
| [HTTPS](HTTPS.md) | TLS in front of the server, with a ready-made Caddy setup |
| [Connected mode and synchronization](Sync.md) | Local copy kept in step with a server |
| [Review, handover and comparison](Review-and-handover.md) | Approval flow, notifications, handovers, text diff |
| [Roadmap and status](Roadmap.md) | What works today, what is next |
| [Development](Development.md) | Build, test, contribute |
| [FAQ](FAQ.md) | Common questions |

The full design is in [`docs/phase-1-design.md`](../phase-1-design.md). Le [README en français](../../README.fr.md) présente le produit.
