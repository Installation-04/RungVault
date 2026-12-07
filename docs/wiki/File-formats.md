# File formats

RungVault accepts **any file**. The registry only adds a vendor and family label and whether the format is text (comparable in a future release).

Registered extensions: `.acd .l5x .l5k .rss .rsp .mer .apa` (Rockwell), `.zap<NN>` (Siemens TIA Portal archives), `.stu .sta .zef .xef .smbp .project` (Schneider), `.cxp .smc2` (Omron), `.cfg .txt` (generic configurations).

> **Verification status.** Checked against public vendor documentation (Dec 2026) and marked `Verified = true`: `.acd .l5x .l5k` (Rockwell Studio 5000 Logix Designer help), `.zap<NN>` (Siemens TIA Portal documentation: `.zap` plus the TIA Portal version number), `.stu .sta .zef .xef` (Schneider Electric Control Expert FAQ), `.cxp .smc2` (Omron file extension list).
>
> Still `Verified = false`: `.rss .rsp .mer .apa .smbp .project` and the generic `.cfg .txt`. No public vendor page confirmed them yet. Source: `src/RungVault.Domain/FormatRegistry.cs`.

Binary formats are stored intact; opening them requires the vendor's software.
