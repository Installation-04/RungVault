# Development

```bash
dotnet build && dotnet test          # .NET 10
dotnet format RungVault.slnx         # must produce no changes
cd web && npm ci && npm run lint && npm test && npm run build
```

Conventions are in [`CLAUDE.md`](../../CLAUDE.md) and [CONTRIBUTING](../../CONTRIBUTING.md): English text, Conventional Commits, fictitious demo data only, clean-room rule. CI (`.github/workflows/ci.yml`) runs tests, lint, the Docker build on Linux and the Windows publish.
