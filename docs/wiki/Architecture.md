# Architecture

```text
src/RungVault.Domain          entities and rules, no dependencies
src/RungVault.Application     interfaces (IBlobStore)
src/RungVault.Infrastructure  EF Core (SQLite, PostgreSQL), DiskBlobStore, VersionService
src/RungVault.Migrations.*    EF migrations, one project per database provider
src/RungVault.Api             ASP.NET Core endpoints and shared composition (Hosting.cs)
src/RungVault.Desktop         WinForms + WebView2 shell hosting the same API on 127.0.0.1
web/                          React + TypeScript UI (i18n en / fr-CA)
tests/RungVault.Tests         unit and API tests
```

One codebase, two editions: the Server (Docker, PostgreSQL) and the Windows app (SQLite) both call `AddRungVault` / `UseRungVault`, so they share endpoints, rules and UI. See the [design document](../phase-1-design.md) for the schema, risks and test plan.
