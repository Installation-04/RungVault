# User guide

All screenshots on this page come from a demo installation with generic, fictitious data (customers, plants, panels and devices that do not exist). They are produced by a script, so they can be regenerated: see [Development](Development.md#screenshots-for-this-wiki).

## The window

![Main window](images/02-main-history.png)

The window follows classic desktop conventions:

- **Menu bar** (File, Edit, View, Tools, Help) and, at the top right, *Notifications* and a menu under your name with *Password*, *Two-step* and *Sign out* (*Users*, *Backups*, *Audit*, *Connection* and *Package* are under the menus, as your role allows). The toolbar shows one highlighted **+ New …** button for what you selected, and the file actions (check out, upload, download) when a device is selected. **Help > Documentation** opens this documentation inside the application, with a search box; it works without Internet access.
- **Toolbar**: create customers, sites, panels, devices and items; check out, upload, download, edit, delete, hand over, refresh.
- **Tree** on the left: customers → sites → panels → devices.
- **List** at the top right: the items (files or project folders) of the selected device, with their current version and who has them checked out.
- **Tabs** below: *Details*, *History*, *Documents*, *Audit* for the selected device or item.
- **Status bar** at the bottom. Files can be dropped onto the window to upload them.

The language (English or fr-CA) and the light or dark theme are switchable at the top right. The first language follows your system.

| French | Dark theme |
| --- | --- |
| ![Main window in French](images/17-main-fr.png) | ![Main window in dark theme](images/18-main-dark.png) |

## First start and sign-in

On first run, create the administrator account. It manages users and access. The password needs at least 10 characters; five wrong passwords lock an account for five minutes.

![First run](images/01-first-run.png)

Administrators then add users with **Users**:

![Users](images/10-users.png)

| Role | Can do |
| --- | --- |
| Administrator | Everything: users, access, forced unlock, global audit, backups |
| Engineering | Everything a technician does, plus approve versions and put them in production |
| Technician | Create and edit the hierarchy, check out, upload, request a review; versions stay in Draft until approved |
| Read-only | Browse and download |

Tick the customers each non-administrator may see: anything else reads as not found, even through the API. Customers a non-administrator creates are assigned to them automatically. **Reset password** asks you for a temporary password; the person must choose their own at the next sign-in, and their other sessions end. **Password** (top right) changes your own.

![Change password](images/15-password.png)

## Organize

1. **New customer**, then select it and click **New site**, select the site and click **New panel**, select the panel and click **New device**.
2. **New device** (and **Edit…**) opens a five-step assistant: identity, make and model, software and firmware, network, review. Manufacturer, model, required software and its version are drop-down lists of common products and engineering software; you can always type something that is not listed. The network step checks the IP address, the mask, the gateway (it must be on the same subnet) and the VLAN. Firmware is typed in as the device shows it: manufacturers publish it per exact catalog number, so it is not listed. The lists are built into the application and are not fetched online.
3. A device holds its sheet: type (PLC, HMI, drive, managed switch, other, or your own word), make, model, catalog and serial numbers, firmware, IP address, mask, gateway, VLAN, required software and version, notes. Open the **Details** tab to read it, and **Edit…** to change it.

![Device sheet](images/03-details.png)

Selecting a deeper node is enough to create a sibling: with a device selected, **New panel** creates a panel in the same site. **Delete…** is a logical deletion: nothing is ever physically removed, and the audit trail keeps the history.

## Version files

1. Select a device, click **New item** (for example `Line1.L5K`), then select the item in the list.
2. Click **Upload**, or drop a file onto the window. Enter a **comment**: it is mandatory. Large files are sent in pieces and resume after a network cut.
3. Each upload creates a new immutable version (v1, v2, …) with author, date, size and SHA-256.
4. In **History**, change a version's state and **Download** any version: the original file name is restored.

Uploading the same content twice stores it only once. A **Project folder (ZIP)** item (choose it in the *Kind* list of **New item**) holds a whole project as a ZIP: its contents are listed with **Contents**, and unsafe archives are refused.

## Check out and check in

![An item checked out](images/09-checked-out.png)

Select an item and click **Check out** to lock it. Others see the lock with your name and can neither check it out nor upload to it. **Check in** uploads a new version and releases the lock; **Undo check-out** releases it without a version. An administrator can **Force unlock**; this is always recorded in the audit trail.

## Review: states, comments and comparison

Every version has a state: **Draft → In review → Approved → In production**. A technician requests a review; engineering or an administrator approves, sends back, or puts an approved version in production. There is no shortcut from Draft to Approved. Details and the table of who may do what are in [Review, handover and comparison](Review-and-handover.md).

**Comments** keep the discussion with the version, for good:

![Comments on a version](images/06-comments.png)

**Compare** shows what changed between two versions, line by line, for text files:

![Comparison of two versions](images/07-compare.png)

For a **project folder** (a ZIP), Compare lists the files that were added, removed or changed between the two versions; **Compare** on a line shows that file line by line when it is text. Binary files are only reported as changed.

## Restore sheet

**Restore** on a version prepares a printable sheet for putting that version back on a machine: the device and its identity (model, serial number, firmware, address), the file with its SHA-256 to check after the download, warnings (not the reference version, not the latest, not in production, checked out by someone), a checklist, and a sign-off. It asks for a reason, which goes to the audit trail and onto the version as a note. RungVault never writes to equipment: the sheet is a procedure to follow with the manufacturer's software.

## Photos and documents

The **Documents** tab of a device holds the photos and documents that belong to it (panel photos, drawings, PDFs). **Add file…** uploads one; images show as thumbnails.

![Documents tab](images/05-documents.png)

## Hand over work

Select a device and click **Hand over…** to pass work to someone: choose the person, write a note (required), and tick the versions and files to include.

![Hand over work](images/08-handover.png)

The recipient is notified and finds it in **Notifications**:

![A technician's notifications](images/19-notifications-technician.png)

## Reasons and traceability

Every change asks **why**: changing the state of a version, editing a device sheet, renaming, deleting or forcing an unlock opens a prompt with a required *Reason*. The reason is recorded in the audit trail with your name and added as a **note on the version** (open *Comments* in the History tab), so the history of a program reads like a logbook. The History tab also shows who made each version. Administrators can filter the **Audit** window by user and dates and export it to CSV to follow a technician's work. `RungVault:Audit:RequireReason=false` makes the reason optional.

## Backup status and search

**Tools > Backup status and search** lists every device with its last backup (up to date, outdated after N days, never), flags devices that share an IP address within the same site, searches devices, IP addresses, serial numbers and programs, and downloads the inventory as CSV. You only see the customers you have access to.

## Importing devices from a CSV file

Select a panel, then **File > Import devices (CSV)…**. The first line names the columns: `name` (required), `type`, `manufacturer`, `model`, `catalog`, `serial`, `firmware`, `ip`, `mask`, `gateway`, `vlan`, `software`, `softwareVersion`, `notes` (commas or semicolons; the French names `nom`, `fabricant`, `modèle`, `série`, `masque`, `passerelle` also work). The file is checked first and every problem is listed by line; nothing is created until all lines are valid, then **Import** creates everything at once. A device whose IP address is already used in the same site is flagged with a warning (the wizard shows the same warning on the network step).

## Reference version

On a program's **History** tab, **Set as reference** marks the version known to run on the machine (engineers and administrators, with a reason). When a later version is uploaded, the program shows *differs from reference* in the list and in **Tools > Backup status and search**, so an untested change does not go unnoticed.

## Device report and QR labels

**File > Device report** opens a printable page (use *Print* to get a PDF): the device sheet, every program with its versions, authors, states, notes and the reasons of each change. **File > Print QR labels…** prints one label per device of the selected panel; scanning it opens the server on that device (the person signs in as usual).

## Reminders

When a device has programs but no new version for 30 days (`RungVault:Reminders:StaleDays`), the administrators and the engineers of that customer get a notification (and an e-mail if SMTP is configured), again every 30 days while it stays that way.

## Compliance

**Tools > Compliance** shows what an audit would ask for, device by device: never backed up, backup too old, a program with no reference version or with no version in production, a latest version that differs from the reference, an address used twice in a site, no address, no serial number, a program checked out for too long. Pick a kind to filter, open a device from the list, or open the **printable report** (save it as PDF from the browser).

## On a phone

The page can be installed from the browser menu (*Install app* or *Add to Home screen*) and then opens like an application, and the page itself opens without a network (it needs HTTPS or `localhost`: on plain HTTP the browser does not allow it). **Tools > Scan a device label** reads a QR label with the camera (Chrome and Edge; on other browsers use the phone's camera app, which opens the same link). In **Photos and documents**, **Take a photo** opens the camera and a photo can be tied to one version (*Goes with*). A photo taken without a network waits in the browser and is sent when the server answers again, once only even if the answer was lost. Nothing else is stored offline: programs and device data are not kept in the browser.

## Two-step verification

**Two-step** (menu under your name, top right) turns on a code from an authenticator app for your account; see [Security](Security.md).

## Audit

The **Audit** tab lists every recorded action on the selected item (who, when, what).

![Audit tab of an item](images/04-item-audit.png)

Administrators also open **Audit** (top right) for the whole trail, with filters (action, user, dates), a CSV export, and an integrity check of the hash chain.

![Audit trail](images/12-audit.png)

## Backups

Administrators open **Backups** to create a backup (optionally encrypted), download it, upload one made elsewhere, verify it and restore it. The same dialog sets the **automatic daily backup**: on or off, time, and how many to keep. Each automatic backup is read back and verified right after it is made; the dialog shows the result of the last one, and when one fails the administrators get a notification (and an e-mail if SMTP is configured) and the audit trail records it.

![Backups](images/11-backups.png)

Restoring replaces everything and signs you out; see [Backup and restore](Backup-and-restore.md).

## Connected mode and transfer packages

**Connection** links this installation to a company server so that a local copy stays in step; **Package** moves customers between installations through a password-protected `.rvpack` file when no network is available. Both are described in [Connected mode and synchronization](Sync.md).

| Connection | Transfer package |
| --- | --- |
| ![Connection](images/13-connection.png) | ![Transfer package](images/14-package.png) |

## Not available yet

See the [roadmap](Roadmap.md) and the honest list in [Connected mode and synchronization](Sync.md): handovers, notifications and lock state stay on one installation; comparison does not understand any manufacturer's file structure.
