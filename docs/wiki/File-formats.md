# File formats

RungVault accepts **any file**. The registry only adds a vendor and family label and whether the format is text (comparable in a future release).

Registered extensions: `.acd .l5x .l5k .rss .rsp .mer .apa` (Rockwell), `.zap<NN>` (Siemens TIA Portal archives), `.stu .sta .zef .xef .smbp .project` (Schneider), `.cxp .smc2` (Omron), `.cfg .txt` (generic configurations).

> The entries are **not yet verified** against public vendor documentation; each carries `Verified = false` in code until checked. Source: `src/RungVault.Domain/FormatRegistry.cs`.

Binary formats are stored intact; opening them requires the vendor's software.
