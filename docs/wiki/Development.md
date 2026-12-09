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

The wiki (`docs/wiki/*.md` and `docs/wiki/images/`) is bundled into the web build (`web/src/docsLib.ts`) and shown by **Help > Documentation**, so it works offline: a new page appears by itself, and a link between pages must be written as `Other-page.md`. The web build therefore needs the `docs/wiki` folder next to `web/` (the Dockerfile copies it).

Conventions are in [`CLAUDE.md`](../../CLAUDE.md) and [CONTRIBUTING](../../CONTRIBUTING.md): English text, Conventional Commits, fictitious demo data only, clean-room rule. CI (`.github/workflows/ci.yml`) runs tests, lint, the Docker build on Linux and the Windows publish.

## Directory tests against a real OpenLDAP

`tests/ldap/start.sh` starts a throw-away `slapd` on `127.0.0.1:3389` with two fictitious people (needs the `slapd` and `ldap-utils` packages). With `RV_TEST_LDAP=127.0.0.1:3389` set, `RealDirectoryTests` run the directory client against it; without the variable they return at once. CI installs `slapd` and sets the variable in the Linux job.

## Browser tests (end to end)

`e2e/` holds Playwright tests that drive the real interface against a running server: first-run setup, building the hierarchy, upload and download, switching to French, the audit viewer and changing a password. CI runs them in the `e2e` job.

To run them locally, publish the server with the web build next to it, start it on an **empty** data folder (the first test creates the administrator), then:

```
cd web && npm ci && npm run build && cd ..
dotnet publish src/RungVault.Api -c Release -o /tmp/rv-app && cp -r web/dist /tmp/rv-app/wwwroot
cd /tmp/rv-app && ASPNETCORE_URLS=http://127.0.0.1:5080 RungVault__DataDir=/tmp/rv-data dotnet RungVault.Api.dll &
cd e2e && npm ci && npx playwright install chromium && npx playwright test
```

Set `CHROMIUM_PATH` to use a browser you already have and `RV_E2E_URL` for another address. Do not leave `src/RungVault.Api/wwwroot` or build output in the source tree, which breaks `dotnet test`.

## Screenshots for this wiki

The images in `docs/wiki/images` are produced by a script, not taken by hand, so they can be redone when the interface changes. `e2e/screenshots/capture.mjs` creates generic, fictitious demo data through the API (never real customers, people or addresses), drives the real interface and saves the pictures. Start the server on an **empty** data folder exactly as for the browser tests above, then:

```
cd e2e && npm ci && npm run screenshots
```

The script replaces every picture; review the changes with `git diff --stat docs/wiki/images` before committing. A shot that no longer matches the interface fails the script rather than producing a wrong picture.

## Publishing the wiki

`docs/wiki` is the source of truth. The `wiki` workflow (on every change to `docs/wiki` on `main`, or by hand) runs `scripts/build_wiki.py`, which rewrites page links for GitHub's wiki, generates the sidebar from the table in Home, and pushes to the `<repo>.wiki` repository. Do not edit the Wiki tab directly: the next sync overwrites it. The wiki repository exists once its first page has been created in the Wiki tab.
