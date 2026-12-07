# Configuration

Settings use ASP.NET Core configuration (environment variables with `__`, or `appsettings.json`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `RungVault:Provider` | `sqlite` | `sqlite` or `postgres` |
| `RungVault:DataDir` | `.` (Windows app: `%LOCALAPPDATA%\RungVault`) | Folder for the SQLite file and blobs |
| `RungVault:ConnectionString` | `Data Source=<DataDir>/rungvault.db` | Database connection |
| `RungVault:BlobRoot` | `<DataDir>/blobs` | File storage folder |
| `RungVault:License:Dir` | `<DataDir>/license` | License file, installation identifier, evaluation start, revocations (see [Licensing](Licensing.md)) |
| `RungVault:Sync:DeviceIdleDays` | 90 | Server: a device unseen for longer is refused (`device_expired`) |
| `RungVault:Sync:MaxOfflineDays` | 90 | Connected installation: locks itself when offline for longer; `0` disables (see [Sync](Sync.md)) |
| `ForwardedHeaders_Enabled` / `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | off | Trust the reverse proxy's `X-Forwarded-*` headers so the session cookie is `Secure` (see [HTTPS](HTTPS.md)) |
| `RungVault:Smtp:*` | off | Optional e-mail notifications (see [Review, handover and comparison](Review-and-handover.md)) |
| `ASPNETCORE_URLS` | — | Listening address (Docker image: `http://+:8080`) |

The schema is managed by EF Core migrations (separate projects for SQLite and PostgreSQL) and applied automatically at startup. Databases created by early development builds with `EnsureCreated` (before 0.1) have no migration history and must be recreated.
