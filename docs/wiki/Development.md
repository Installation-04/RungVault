# Development

```bash
dotnet build && dotnet test          # .NET 10
dotnet format RungVault.slnx         # must produce no changes
cd web && npm ci && npm run lint && npm test && npm run build
```

Tests run on SQLite by default. To run them on PostgreSQL, point at a disposable server (each test creates and drops its own database):

```bash
RV_TEST_PROVIDER=postgres RV_TEST_POSTGRES="Host=localhost;Username=postgres;Password=..." dotnet test
```

Adding a migration (after changing the model, once per provider):

```bash
cd src/RungVault.Migrations.Sqlite   && dotnet ef migrations add <Name>
cd src/RungVault.Migrations.Postgres && dotnet ef migrations add <Name>
```

A test fails if the model and the migrations diverge.

Conventions are in [`CLAUDE.md`](../../CLAUDE.md) and [CONTRIBUTING](../../CONTRIBUTING.md): English text, Conventional Commits, fictitious demo data only, clean-room rule. CI (`.github/workflows/ci.yml`) runs tests, lint, the Docker build on Linux and the Windows publish.
