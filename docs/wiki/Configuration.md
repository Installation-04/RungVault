# Configuration

Settings use ASP.NET Core configuration (environment variables with `__`, or `appsettings.json`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `RungVault:Provider` | `sqlite` | `sqlite` or `postgres` |
| `RungVault:DataDir` | `.` (Windows app: `%LOCALAPPDATA%\RungVault`) | Folder for the SQLite file and blobs |
| `RungVault:ConnectionString` | `Data Source=<DataDir>/rungvault.db` | Database connection |
| `RungVault:BlobRoot` | `<DataDir>/blobs` | File storage folder |
| `RungVault:Smtp:*` | off | Optional e-mail notifications (see [Review, handover and comparison](Review-and-handover.md)) |
| `ASPNETCORE_URLS` | — | Listening address (Docker image: `http://+:8080`) |

The schema is managed by EF Core migrations (separate projects for SQLite and PostgreSQL) and applied automatically at startup. Databases created by early development builds with `EnsureCreated` (before 0.1) have no migration history and must be recreated.
