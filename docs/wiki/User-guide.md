# User guide

The window follows classic desktop conventions: menu bar, toolbar, tree on the left, list on the right, tabs below (Details, History, Documents, Audit) and a status bar. The language (English / fr-CA) and light/dark theme are switchable at the top right.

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

## Not available yet

Check-out/check-in locks, users and roles, audit tab, documents and photos, backup/restore, connected mode and synchronization. See the [roadmap](Roadmap.md).
