# UT4 Replay Browser

A Windows and Linux desktop app for finding Unreal Tournament 4 matches, checking recorded rosters and archiving public replays. It targets UT4 build 3525360. You can search downloaded matches with the game closed.

## Run

Download the package for your platform from [Releases](https://github.com/sam46/UT4ReplayBrowser/releases). Both builds are unsigned. Use the SHA-256 checksums in the release to verify your download.

**Windows** requires .NET Framework 4.8. Put **UT4ReplayBrowser.exe** in a writable folder and run it.

**Linux x86-64** targets Ubuntu 24.04 with X11 or XWayland. The tarball includes a Mono-bundled ELF executable and the Mono copyright notice. It uses system graphics libraries and Mono's native support libraries and trust store. Install the dependencies, extract **UT4ReplayBrowser-linux-x64.tar.gz** and run the executable from a desktop terminal.

```bash
sudo apt-get install libgdiplus ca-certificates-mono fonts-dejavu-core xdg-utils
tar -xzf UT4ReplayBrowser-linux-x64.tar.gz
./UT4ReplayBrowser
```

On Linux the window minimizes normally. Leave it open for background work. Closing the window exits the app. The Linux app stores preferences and indexes under `~/.local/share/UT4ReplayBrowser` and defaults to `~/.local/share/UT4ReplayArchive` for downloads. The XDG data directory can override these locations.

The browser opens the recent public list. It caches that list and refreshes it on startup after five minutes. The community replay service controls availability and how far back the list reaches. **My replays** asks for permission before sending your UT4 account ID to the service. Personal listings stay in memory.

For playback, double-click a public match to copy its play command. At the UT4 main menu, press **~**, paste the command and press **Enter**. UT4 handles streaming and playback. If the last frame hangs and the console responds, use **Copy disconnect** to leave the match. This command also disconnects you from a live game.

## Search

- **Saved matches** lists completed downloads. The browser indexes the local recording and its checkpoints on startup and after each download. It checks for other changes every five minutes while open, including in the tray. Automatic downloads can stay off. Cached details speed up later launches.
- **Search** combines words across maps, replay IDs, players, bots, servers and game modes. For example, type `alex carnage` to find rows containing both words. The local player picker and server menu narrow results to specific names.
- **Retention** lets you check several players or servers. Type to narrow suggestions or use **Add exact** for a name you haven't seen yet. **Search saved** and **Search current list** apply these criteria without changing retention. **Clear active rule** removes this filter.
- **Index list** fetches small samples of online replays on demand. **Scan checkpoints** inspects more snapshots. These requests take time. The public list itself omits player names.
- The roster shows distinct recorded display names. It separates recognized bots and skips recognized spectators. Sampling, name changes and unsupported records can cause omissions. A greeting can identify a server community but cannot verify its operator. Names do not identify accounts.

## Backup and retention

Choose the archive folder on **Backup**. On Windows, the default is **E:\UT4ReplayArchive** when that drive exists. Otherwise the app uses the UT4ReplayArchive folder under local application data.

**Back up this match** on the Replays tab saves the selected finished recording directly. This works on recent matches and personal results. During a bulk backup, your selection goes next. It bypasses the backup filters below. Retention still applies. The button shows whether the match is already saved or still live.

**Back up once** processes the current listing. **Enable automatic backups** polls every five minutes, resumes interrupted downloads and retries failures. The same backup filters apply to both. Stop an active backup to edit them. With no filters checked, the app backs up every finished public match it sees. Search filters on Replays are independent.

| Backup filter | How it works |
| --- | --- |
| Only my games | Uses the same UT4 account lookup as My replays. Confirm sending the account ID to the replay service during backups. You need one identifiable account. A missing or changed account pauses personal backups. |
| Players | Select one or more exact display names. By default a match featuring any selected player qualifies. Check **Require all selected players** for games they played together. Other participants can be present. Players and Only my games replace one another. |
| Game mode | Choose any of the selected modes. |
| Server | Choose any of the selected server names. |

Every checked category must match. For example, select two players, Deathmatch and Unreal Carnage to save Deathmatch games hosted by Unreal Carnage that feature either player. Click a filter’s selection to choose from indexed names or use **Add exact**. Matching ignores case. The browser remembers your choices.

The browser checks cached details or samples the opening and checkpoints before a full download. This uses some bandwidth even for skipped matches. A short appearance between checkpoints, an unknown host or an unsupported mode can cause a match to be skipped. Use **Back up this match** when you know which one you want. Completed backups are never removed by changing these filters.

**Archive folder** shows the total size of files including pending downloads. The app recalculates it in the background when you open Backup, after saves and every 30 seconds while the tab is visible. Linked folders are skipped. Downloads preserve 10 GiB of free space. Recordings can expire before download.

On Windows, minimize to the tray. Gray means automatic downloads are off, blue indicates a one-time run, green means enabled, and amber indicates a retry or wait. Right-click for controls or **Exit**. Both platforms remember automatic backup mode for the next launch. The app installs no startup task or system service.

### Keep only selected matches

**Retention starts off.** Open **Retention**, check one or more exact names, then inspect the saved preview. Matching ignores case. Within each list, any checked name qualifies. With both lists selected, **OR** keeps either match and **AND** requires both a selected host and a selected player. Empty lists impose no restriction. For example, select Unreal Carnage and Phoenix plus two players, then use **AND** to keep appearances by either player on either host.

**Enable retention** requires confirmation. It applies to existing and future completed downloads for this archive, including direct backups. Retention examines the entire recording after download. The default grace period starts at the first exclusion and lasts 24 hours. You can choose seven days or immediate removal. The active policy column shows pending deadlines. During the grace period, excluded files remain searchable. Disable or change the policy to cancel those deadlines.

**Removal permanently deletes replay files.** The browser checks the rule again against the full recording and verifies the backup manifest. It protects missing required metadata, changed files, extra files and linked folders. Detected rosters can still be incomplete. Keep a separate copy of irreplaceable recordings. Cleanup runs while the app is open and resumes on launch. The current policy remembers removals to prevent duplicate downloads. Changing or disabling the policy lets future backups fetch those matches again if the service still offers them.

## Files and privacy

The archive contains completed recordings in **Matches**, partial downloads in **Pending**, and a backup log. Double-click a saved row to open its folder. Playback of the saved format in UT4 has not been verified.

The app stores cached public listings, backup preferences, replay details (including display names) and archive-specific retention rules beside the executable on Windows or in the per-user data directory on Linux. Keep these private. The build uses only tracked application files.

## Continuous integration and releases

The [build workflow](.github/workflows/build-release.yml) tests Windows and Linux on pull requests, branch pushes, manual runs and version tags. Each run keeps its build artifacts for seven days. Only pushes of tags such as `v1.2.0` publish a GitHub release. Both jobs must pass. The release job publishes the tested Windows executable, Linux tarball and `SHA256SUMS.txt`. An already published version stays unchanged.

To release a tested commit, choose a new version, create its tag and push that tag to GitHub.

```bash
git tag v1.3.0
git push origin v1.3.0
```

## Build and test

On Ubuntu 24.04 x86-64 the build uses Mono and checks the extracted executable under a virtual display.

```bash
sudo apt-get install mono-devel libgdiplus ca-certificates-mono xvfb xauth fonts-dejavu-core
bash build-linux.sh --test
```

Run Windows PowerShell in the source folder with the .NET Framework compiler installed. Close any browser running from this folder first.

```powershell
.\Build.ps1 -Test
```

The offline tests generate sample data, exercise the Windows Forms filters and use a temporary archive for backup, indexing and deletion tests. Omit the switch for a build only. The optional environment variable UT4_TEST_LIBRARY=1 adds a hidden-window check against an existing local archive with a recognized player and server. It disables backup and retention actions during the check. UT4_TEST_RENDER=1 is a separate live test that requires a cached listing and contacts the public service.
