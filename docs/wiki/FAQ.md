# FAQ

**Can I copy or reuse the code?** Not without written permission: the repository is source-available for reading and personal evaluation only. See [LICENSE](../../LICENSE).

**Can it read my .ACD or .zap file?** No. It stores and versions files intact; opening them needs the vendor's software.

**Does it talk to my PLCs?** No. Nothing is written to equipment, and there is no equipment communication before 1.0.

**Where is my data?** On your PC (Local) or your server (Docker volumes). No cloud, no telemetry.

**Can two people edit the same file?** Check-out locks prevent it on one server. Offline copies synchronize through the server: parallel versions are both kept and a person chooses (see [Connected mode and synchronization](Sync.md)).

**Is the French UI complete?** Yes, every UI string exists in English and fr-CA; a test enforces matching keys.

**What happens if my license ends?** Nothing is hidden or deleted. After a 30-day grace period, creating more than the Community ceilings (2 users, 1 customer, 10 devices) is refused, and connected mode closes. You can always read, download, export and back up. See [Licensing](Licensing.md).

**Does RungVault phone home to check my license?** No. The license file is verified locally with public keys inside the application.
