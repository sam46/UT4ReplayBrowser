# UT4 Replay Browser development

For downloads and installation, see the [README](README.md). Run the commands below from the repository root.

## Build and test

### Windows

Use Windows PowerShell with the .NET Framework compiler, Visual Studio's Desktop development with C++ workload and the Windows SDK. Exit any copy of the browser running from this folder, including one minimized to the tray. The build runs without UT4 installed.

```powershell
.\Build.ps1 -Test
```

[Build.ps1](Build.ps1) produces `UT4ReplayBrowser.exe` with the plugin embedded, plus `dist/ReplaySource-Win64.zip` for manual installation. Omit `-Test` to build only.

### Linux x86-64

On Ubuntu 24.04, install Mono and the virtual display tools, then run the [Linux build script](build-linux.sh).

```bash
sudo apt-get install mono-devel libgdiplus ca-certificates-mono xvfb xauth fonts-dejavu-core
bash build-linux.sh --test
```

The script creates `dist/UT4ReplayBrowser-linux-x64.tar.gz` with the bundled ELF executable and Mono copyright notice. With `--test`, it extracts the package and opens all four tabs under Xvfb. Omit `--test` to build only.

## Test coverage

Both builds run [ArchiveTests.cs](ArchiveTests.cs) in test mode. The tests use simulated replay responses and a temporary archive to check roster parsing, indexing, backup filters, interrupted downloads and retention. The default tests run offline.

Windows also runs [Test-Replays.ps1](Test-Replays.ps1) to check replay commands and UI filters. Set one of these environment variables to `1` before running the script for additional checks.

| Variable | What it checks |
| --- | --- |
| `UT4_TEST_CACHE` | Uses the cached public listing when available, otherwise uses generated matches. |
| `UT4_TEST_LIBRARY` | Opens a hidden window and searches an existing local archive. Requires an indexed match with a recognized player and server. Backup and retention actions stay disabled during the check. |
| `UT4_TEST_RENDER` | Contacts the public replay service and renders the UI. Use an existing cached listing for this live check. |

## Local playback

Each session opens a single finished recording on a random IPv4 loopback port. The HTTP service uses a random path and an alias for the replay ID. It serves the archived header, the original chunk timings and byte ranges, and the saved checkpoints. UT4 requires a 204 response for viewer updates. No replay requests are forwarded to the cloud.

### ReplaySource for Windows

[ReplaySource](ReplaySource/ReplaySource.cpp) adds `demofrom <server> <id>` to UT4 Win64 build 3525360. Use **Updates → Install ReplaySource** for the bundled version. The installer checks the build, stages and verifies the two plugin files, and leaves existing installations alone. If needed, choose **Locate UT4** to select the game executable. For manual installation extract [ReplaySource-Win64.zip](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/ReplaySource-Win64.zip) into the game's `UnrealTournament\Plugins` folder.

The normal Windows build creates import libraries from the public symbol names in `ReplaySource/*.def`. To build the plugin alone and check these imports against an installed game, run the following command with your installation folder.

```powershell
$game = 'E:\UnrealTournament'
.\ReplaySource\Build.ps1 -GameRoot $game -Test
```

Restart UT4 after installing. Restart the browser as well if you installed manually. To uninstall, close UT4 and move the **ReplaySource** folder out of **Plugins**.

The browser supplies a loopback address with an ephemeral port and a random path. Omit the scheme because the UT4 console can interpret `//` as a comment. Copying a saved command protects that match from deletion while it is served. Use **Stop local stream** to invalidate it manually. The browser also closes idle listeners after 15 minutes. Shift-click **Copy play command** on a saved match to open its folder.

The [original command handler](https://github.com/JimmieKJ/unrealTournament/blob/clean-master/Engine/Source/Runtime/Engine/Private/World.cpp) reads one argument. ReplaySource registers a separate handler through Unreal's console API. It temporarily selects the HTTP streamer and server in the running game's config cache, calls the original handler with the replay ID and restores the old values as soon as the call returns. The [HTTP streamer](https://github.com/JimmieKJ/unrealTournament/blob/clean-master/Engine/Source/Runtime/NetworkReplayStreaming/HttpNetworkReplayStreaming/Private/HttpNetworkReplayStreaming.cpp) reads its server URL during construction. The plugin doesn't write config files or replace any engine binaries.

For a trusted custom replay service, add a named HTTPS endpoint to your profile's `Config\WindowsNoEditor\Engine.ini` before starting UT4. For example, `demofrom league <id>` uses the following entry. Replace the example URL with a compatible replay API. UT4 may include your account ID in replay requests, so only configure servers you trust.

```ini
[ReplaySource.Servers]
league="https://replays.example.org/"
```

Test with a saved replay, run `disconnect`, then use the ordinary `demoplay <id>` command for a public replay in the same game process. The plugin build links to exported functions from the installed UT4 modules. Keep the generated libraries and game binaries out of Git.

### Separate playback session

**Play locally** uses `-saveddirsuffix=UT4ReplayBrowser`. It writes the loopback URL to the separate profile, stages copies of installed packages, and restores the previous profile configuration when UT4 exits. The regular `Saved` folder is read-only to the launcher. The game can still use its own network services.

On Windows the browser waits for the menu log entry and posts console key events to the foreground window of the launched process. Only a generated `demoplay` command is sent. Copying the command cancels pending automation. On Linux use the manual console command.

The offline suite checks the HTTP protocol, seeking, profile restoration, listener shutdown and retention during playback. For an end-to-end check with UT4 installed, play an unlisted local replay, seek both ways, close UT4 and check that the listener and temporary packages are gone.

## Source files

| Area | Files |
| --- | --- |
| HTTP transfer tracking and the tab-bar indicator | [NetworkActivity.cs](NetworkActivity.cs) |
| Window layout, sidebar and themed controls | [LauncherStyle.cs](LauncherStyle.cs) |
| Version checks, verified downloads and plugin installation | [Updates.cs](Updates.cs), [ReplaySourceInstaller.cs](ReplaySourceInstaller.cs) |
| Local archive indicators and cloud header checks | [ReplayAvailability.cs](ReplayAvailability.cs) |
| Match bookmarks and the Favorites view | [Favorites.cs](Favorites.cs) |
| Playback dialog, isolated game launch and local HTTP service | [LocalPlayback.cs](LocalPlayback.cs), [PlaybackProfile.cs](PlaybackProfile.cs), [LocalReplayServer.cs](LocalReplayServer.cs) |
| Windows Forms browser and platform paths | [UT4Replays.cs](UT4Replays.cs), [Platform.cs](Platform.cs) |
| Replay parsing, match details and local indexing | [MatchDetails.cs](MatchDetails.cs), [ShockCombos.cs](ShockCombos.cs), [MatchPanel.cs](MatchPanel.cs), [LibraryIndex.cs](LibraryIndex.cs) |
| Backup UI, preview, filters and downloads | [BackupTab.cs](BackupTab.cs), [BackupControls.cs](BackupControls.cs), [BackupPreview.cs](BackupPreview.cs), [BackupFilters.cs](BackupFilters.cs), [ReplayArchive.cs](ReplayArchive.cs) |
| Retention rules and preview | [Retention.cs](Retention.cs), [RetentionTab.cs](RetentionTab.cs) |

Both build scripts list source files explicitly. When adding a source file, update both lists and the repository's [.gitignore](.gitignore) allowlist. Keep local settings, caches and replay archives out of commits and releases.

## Shock combo counts

The local indexer scans complete recordings for positive damage in UT4's `DemoNotifyCausedHit` messages. It resolves the damage class from each replay’s exports and links respawned characters to their player state. It counts at most one qualifying blast per player per replay frame and ignores self-hits. The maximum is an estimate based on recorded hits. Custom damage classes or missing messages can affect it.

Checkpoints alone lack the hit history. A missing value means the recording has yet to be indexed or the parser could not determine the count. Increment `ShockCombos.Version` when the parser changes so saved matches are reindexed automatically.

## Continuous integration and releases

The [GitHub Actions workflow](.github/workflows/build-release.yml) builds and tests Windows and Linux on branch pushes, pull requests, manual runs and version tags. Each run keeps its build artifacts for seven days.

To publish a release, check out the tested commit and push a new tag in the form `vMAJOR.MINOR.PATCH`. Replace the example version with the next unused version.

```bash
git tag v1.4.0
git push origin v1.4.0
```

Only a version tag push triggers publication. Both build jobs must pass before the workflow publishes `UT4ReplayBrowser.exe`, `UT4ReplayBrowser-linux-x64.tar.gz`, `ReplaySource-Win64.zip` and `SHA256SUMS.txt`. An already published release stays unchanged.

The build scripts embed the release tag as the assembly version. To test a version locally, run `.\Build.ps1 -Version 1.7.0 -Test` or `GITHUB_REF=refs/tags/v1.7.0 bash build-linux.sh --test`. Update the development baseline in `Updates.cs` when starting a new version. The updater compares numeric versions and requires the exact platform asset and SHA-256 digest from the public GitHub Releases API. The digest detects a damaged download. It does not authenticate the publisher independently of GitHub.
