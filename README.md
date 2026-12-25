# UT4 Replay Browser

Find, search and back up Unreal Tournament 4 replays for build 3525360. You can browse matches with the game closed. Playback requires UT4.

**Local playback** works in builds with the **Play locally** button. Older releases require the original cloud recording. If the button is missing, [build from source](DEVELOPMENT.md#build-and-test) or use a release that includes local playback.

## Download and run

### Windows

1. Download [latest UT4ReplayBrowser.exe](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser.exe) from the GitHub [Releases](https://github.com/sam46/UT4ReplayBrowser/releases) tab.
2. Run it from a folder you can write to so the app can install updates. No installer is needed.

Requires .NET Framework 4.8.

### Linux x64

1. Download [latest UT4ReplayBrowser-linux-x64.tar.gz](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser-linux-x64.tar.gz) from the GitHub [Releases](https://github.com/sam46/UT4ReplayBrowser/releases) tab.
2. On Ubuntu 24.04 with X11 or XWayland, open a terminal in the download folder and run these commands.

```bash
sudo apt-get install libgdiplus ca-certificates-mono fonts-dejavu-core xdg-utils
tar -xzf UT4ReplayBrowser-linux-x64.tar.gz
./UT4ReplayBrowser
```

Both builds are unsigned. [SHA-256 checksums](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/SHA256SUMS.txt) · [All releases](https://github.com/sam46/UT4ReplayBrowser/releases) · [Developer guide](DEVELOPMENT.md)

### Updates and app data

Open **Updates** and click **Check for updates**. If a newer release is available, choose **Update** to download it, verify its SHA-256 checksum and restart the browser.

Settings, favorites and replay indexes live in `%LOCALAPPDATA%\UT4ReplayBrowser` on Windows and usually `~/.local/share/UT4ReplayBrowser` on Linux. On Windows, run the new version beside the old settings once to import them. The original files stay in place. Your replay archive stays in the folder you selected.

### Play a backup

Close UT4, open **Saved matches** and double-click a match. You can also select **Play locally** on any match marked **On disk**. The browser starts UT4 with a separate profile and serves the recording from your computer, even if the cloud copy is gone. If a map or mod version differs, put a matching copy in the playback folder shown in the warning and retry.

On Windows, leave UT4 in front while it starts. On Linux, or if automatic playback stalls, use **Copy play command** in the **Local replay** window, press `~` in UT4, paste and press Enter. Close UT4 to end the session. Shift-click **Play locally** to change the game executable.

### Replay status legend

Click a star or press **Ctrl+D** in the match list to bookmark a replay. **Favorites** keeps those entries across restarts. Stars don’t download recordings or override retention.

**On disk** shows whether the selected backup folder contains the match. **Saved matches** lists local copies and shows their **Cloud** status.

| Cloud status | Meaning |
| --- | --- |
| Listed | The match appeared in the latest public list loaded by the app. |
| Not listed | The match was absent from that list. It may still be online. |
| Checking | The app is requesting the replay header. |
| Online | The server returned a valid replay header. Full playback is unverified. |
| Not found | The server reported the replay header missing (HTTP 404 or 410). |
| Unknown | No public list is loaded, or the check was inconclusive. |

Use **Check cloud** for one saved match or **Check cloud list** for the filtered list. Both request only replay headers.
