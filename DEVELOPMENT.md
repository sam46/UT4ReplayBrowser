# UT4 Replay Browser development

For downloads and installation, see the [README](README.md). Run the commands below from the repository root.

## Build and test

### Windows

Use Windows PowerShell with the .NET Framework compiler installed. Exit any copy of the browser running from this folder, including one minimized to the tray.

```powershell
.\Build.ps1 -Test
```

[Build.ps1](Build.ps1) produces `UT4ReplayBrowser.exe` in the repository root and reports its SHA-256 checksum. Omit `-Test` to build only.

### Linux x86-64

On Ubuntu 24.04, install Mono and the virtual display tools, then run the [Linux build script](build-linux.sh).

```bash
sudo apt-get install mono-devel libgdiplus ca-certificates-mono xvfb xauth fonts-dejavu-core
bash build-linux.sh --test
```

The script creates `dist/UT4ReplayBrowser-linux-x64.tar.gz` with the bundled ELF executable and Mono copyright notice. With `--test`, it extracts the package and opens all three tabs under Xvfb. Omit `--test` to build only.

## Test coverage

Both builds run [ArchiveTests.cs](ArchiveTests.cs) in test mode. The tests use simulated replay responses and a temporary archive to check roster parsing, indexing, backup filters, interrupted downloads and retention. The default tests run offline.

Windows also runs [Test-Replays.ps1](Test-Replays.ps1) to check replay commands and UI filters. Set one of these environment variables to `1` before running the script for additional checks.

| Variable | What it checks |
| --- | --- |
| `UT4_TEST_CACHE` | Uses the cached public listing when available, otherwise uses generated matches. |
| `UT4_TEST_LIBRARY` | Opens a hidden window and searches an existing local archive. Requires an indexed match with a recognized player and server. Backup and retention actions stay disabled during the check. |
| `UT4_TEST_RENDER` | Contacts the public replay service and renders the UI. Use an existing cached listing for this live check. |

## Source files

| Area | Files |
| --- | --- |
| HTTP transfer tracking and the tab-bar indicator | [NetworkActivity.cs](NetworkActivity.cs) |
| Local archive indicators and cloud header checks | [ReplayAvailability.cs](ReplayAvailability.cs) |
| Windows Forms browser and platform paths | [UT4Replays.cs](UT4Replays.cs), [Platform.cs](Platform.cs) |
| Replay parsing, match details and local indexing | [MatchDetails.cs](MatchDetails.cs), [MatchPanel.cs](MatchPanel.cs), [LibraryIndex.cs](LibraryIndex.cs) |
| Backup UI, preview, filters and downloads | [BackupTab.cs](BackupTab.cs), [BackupControls.cs](BackupControls.cs), [BackupPreview.cs](BackupPreview.cs), [BackupFilters.cs](BackupFilters.cs), [ReplayArchive.cs](ReplayArchive.cs) |
| Retention rules and preview | [Retention.cs](Retention.cs), [RetentionTab.cs](RetentionTab.cs) |

Both build scripts list source files explicitly. When adding a source file, update both lists and the repository's [.gitignore](.gitignore) allowlist. Keep local settings, caches and replay archives out of commits and releases.

## Continuous integration and releases

The [GitHub Actions workflow](.github/workflows/build-release.yml) builds and tests Windows and Linux on branch pushes, pull requests, manual runs and version tags. Each run keeps its build artifacts for seven days.

To publish a release, check out the tested commit and push a new tag in the form `vMAJOR.MINOR.PATCH`. Replace the example version with the next unused version.

```bash
git tag v1.4.0
git push origin v1.4.0
```

Only a version tag push triggers publication. Both build jobs must pass before the workflow publishes `UT4ReplayBrowser.exe`, `UT4ReplayBrowser-linux-x64.tar.gz` and `SHA256SUMS.txt`. An already published release stays unchanged.
