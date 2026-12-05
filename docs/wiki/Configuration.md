# Configuration

Settings use ASP.NET Core configuration (environment variables with `__`, or `appsettings.json`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `RungVault:Provider` | `sqlite` | `sqlite` or `postgres` |
| `RungVault:DataDir` | `.` (Windows app: `%LOCALAPPDATA%\RungVault`) | Folder for the SQLite file and blobs |
| `RungVault:ConnectionString` | `Data Source=<DataDir>/rungvault.db` | Database connection |
| `RungVault:BlobRoot` | `<DataDir>/blobs` | File storage folder |
| `ASPNETCORE_URLS` | — | Listening address (Docker image: `http://+:8080`) |

The database schema is currently created automatically at startup; migrations are planned.
