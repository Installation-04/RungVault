# User guide

The window follows classic desktop conventions: menu bar, toolbar, tree on the left, list on the right, tabs below (Details, History, Documents, Audit) and a status bar. The language (English / fr-CA) and light/dark theme are switchable at the top right.

## Sign in

On first run, create the administrator account. Administrators then add users (toolbar **Users** at the top right): choose a role and tick the customers each non-administrator may see. Five wrong passwords lock an account for five minutes.

| Role | Can do |
| --- | --- |
| Administrator | Everything: users, access, forced unlock, global audit |
| Engineering | Everything a technician does, plus set versions to Validated or In production |
| Technician | Create and edit hierarchy, check out, upload; versions stay in Draft |
| Read-only | Browse and download |

Non-administrators only see the customers assigned to them; anything else reads as not found. Customers a non-administrator creates are assigned to them automatically.

## Organize

1. **New customer**, then select it and click **New site**, select the site and click **New panel**, select the panel and click **New device**.
2. A device holds its sheet: type (PLC, HMI, drive, managed switch, other), make, model, catalog and serial numbers, firmware, IP address, mask, gateway, VLAN, required software and version, notes. See them in the **Details** tab.

Selecting a deeper node is enough to create a sibling: for example, with a device selected, **New panel** creates a panel in the same site.

## Version files

1. Select a device, click **New item** (for example `Line1.ACD`), then select the item in the list.
2. Click **Upload** (or drop a file onto the window). Choose the file and enter a **comment**: it is mandatory.
3. Each upload creates a new immutable version (v1, v2, …) with author, date, size and SHA-256.
4. In **History**, set a version's state (Draft, Validated, In production) and **Download** any version. The original file name is restored.

Uploading the same content twice stores it only once.

## Check out and check in

Select an item and click **Check out** to lock it. Others see 🔒 with your name and can neither check it out nor upload to it. **Check in** (the Upload button while you hold the lock) uploads a new version and releases the lock; **Undo check-out** releases it without a version. An administrator can **Force unlock**; this is always recorded in the audit trail.

The **Audit** tab lists every recorded action on the selected item (who, when, what).

## Backups

Administrators open **Backups** (top right) to create a backup, download it, or restore one. See [Backup and restore](Backup-and-restore.md). Restoring replaces everything and signs you out.

## Not available yet

Documents and photos, backup/restore, connected mode and synchronization. See the [roadmap](Roadmap.md).
