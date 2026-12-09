# File formats

RungVault accepts **any file**. The registry only adds a vendor and family label and whether the format is text (comparable in a future release).

Registered extensions: `.acd .l5x .l5k .rss .rsp .mer .apa` (Rockwell), `.zap<NN>` (Siemens TIA Portal archives), `.stu .sta .zef .xef .smbp .project` (Schneider), `.cxp .smc2` (Omron), `.cfg .txt` (generic configurations).

> **Verification status.** Checked against public vendor documentation (Dec 2026) and marked `Verified = true`: `.acd .l5x .l5k` (Rockwell Studio 5000 Logix Designer help), `.zap<NN>` (Siemens TIA Portal documentation: `.zap` plus the TIA Portal version number), `.stu .sta .zef .xef` (Schneider Electric Control Expert FAQ), `.cxp .smc2` (Omron file extension list), `.dcparamsbak .dcsafety` (ABB Drive Composer documentation), `.wzp .dwp` (Yaskawa DriveWizard manual).
>
> Still `Verified = false`: `.rss .rsp .mer .apa .smbp .project`, the Rockwell drive files `.dsp .dno .iuux` (only third-party sources so far), the PACTware `.pwp` (extension not confirmed) and the generic `.cfg .txt`. No public vendor page confirmed them yet. Source: `src/RungVault.Domain/FormatRegistry.cs`.

Binary formats are stored intact; opening them requires the vendor's software.


## Drives and instrumentation

Drive parameter backups of any brand and HART / FDT (PACTware) instrument backups are accepted like any other file: the registry only labels them. A new device type, **Instrument (HART / FDT)**, exists for transmitters and field instruments. No HART or PACTware extension is claimed as verified. RungVault still never communicates with equipment.
