# UT4 Replay Browser

A Windows desktop app for finding Unreal Tournament 4 matches, checking recorded rosters and archiving public replays. It targets UT4 build 3525360. You can search downloaded matches with the game closed.

## Run

Download **UT4ReplayBrowser.exe** from [Releases](https://github.com/sam46/UT4ReplayBrowser/releases). Put it in a writable folder on a Windows PC with .NET Framework 4.8. The executable is unsigned. No installer is required.

The browser opens the recent public list. It caches that list and refreshes it on startup after five minutes. The community replay service controls availability and how far back the list reaches. **My replays** asks for permission before sending your UT4 account ID to the service. Personal listings stay in memory.

For playback, double-click a public match to copy its play command. At the UT4 main menu, press **~**, paste the command and press **Enter**. UT4 handles streaming and playback. If the last frame hangs and the console responds, use **Copy disconnect** to leave the match. This command also disconnects you from a live game.

## Search

- **Saved matches** lists completed downloads. The browser indexes the local recording and its checkpoints on startup and after each download. It checks for other changes every five minutes while open, including in the tray. Automatic downloads can stay off. Cached details speed up later launches.
- **Search** combines words across maps, replay IDs, players, bots, servers and game modes. For example, type `alex carnage` to find rows containing both words. The local player picker and server menu narrow results to specific names.
- **Retention** lets you check several players or servers. Type to narrow suggestions or use **Add exact** for a name you haven't seen yet. **Search saved** and **Search current list** apply these criteria without changing retention. **Clear active rule** removes this filter.
- **Index list** fetches small samples of online replays on demand. **Scan checkpoints** inspects more snapshots. These requests take time. The public list itself omits player names.
- The roster shows distinct recorded display names. It separates recognized bots and skips recognized spectators. Sampling, name changes and unsupported records can cause omissions. A greeting can identify a server community but cannot verify its operator. Names do not identify accounts.

## Backup and retention

Choose the archive folder on **Backup**. The default is **E:\UT4ReplayArchive** when that drive exists. Otherwise the app uses the UT4ReplayArchive folder under local application data.

**Back up once** downloads finished matches in the current public listing. **Enable automatic backups** polls every five minutes, resumes interrupted downloads and retries failures. The app preserves 10 GiB of free space. Search filters do not limit downloads. A match that expires before download can be missed.

Minimize to the Windows tray. Gray means automatic downloads are off, blue indicates a one-time run, green means enabled, and amber indicates a retry or wait. Right-click for controls or **Exit**. The app remembers automatic backup mode for the next launch. It installs no startup task or system service.

### Keep only selected matches

**Retention starts off.** Open **Retention**, check one or more exact names, then inspect the saved preview. Matching ignores case. Within each list, any checked name qualifies. With both lists selected, **OR** keeps either match and **AND** requires both a selected host and a selected player. Empty lists impose no restriction. For example, select Unreal Carnage and Phoenix plus two players, then use **AND** to keep appearances by either player on either host.

**Enable retention** requires confirmation. It applies to existing and future completed downloads for this archive. The app downloads matches before deciding because the public feed lacks reliable rosters. The default grace period starts at the first exclusion and lasts 24 hours. You can choose seven days or immediate removal. The active policy column shows pending deadlines. During the grace period, excluded files remain searchable. Disable or change the policy to cancel those deadlines.

**Removal permanently deletes replay files.** The browser checks the rule again against the full recording and verifies the backup manifest. It protects missing required metadata, changed files, extra files and linked folders. Detected rosters can still be incomplete. Keep a separate copy of irreplaceable recordings. Cleanup runs while the app is open and resumes on launch. The current policy remembers removals to prevent duplicate downloads. Changing or disabling the policy lets future backups fetch those matches again if the service still offers them.

## Files and privacy

The archive contains completed recordings in **Matches**, partial downloads in **Pending**, and a backup log. Double-click a saved row to open its folder. Playback of the saved format in UT4 has not been verified.

The app stores cached public listings, backup preferences, replay details (including display names) and archive-specific retention rules beside the executable. Keep these private. Only source code, tests and documentation belong in this repository.

## Build and test

Run Windows PowerShell in the source folder with the .NET Framework compiler installed. Close any browser running from this folder first.

```powershell
.\Build.ps1 -Test
```

The offline tests generate sample data, exercise the Windows Forms filters and use a temporary archive for backup, indexing and deletion tests. Omit the switch for a build only. The optional environment variable UT4_TEST_LIBRARY=1 adds a hidden-window check against an existing local archive with a recognized player and server. It disables backup and retention actions during the check. UT4_TEST_RENDER=1 is a separate live test that requires a cached listing and contacts the public service.
