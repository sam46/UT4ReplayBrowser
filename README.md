# UT4 Replay Browser

Find matches by player, server or map and save replays before they disappear from the public list. Playback requires Unreal Tournament 4 (build 3525360).

**Download** · [Windows (.exe)](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser.exe) · [Linux x64 (.tar.gz)](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser-linux-x64.tar.gz) · [All releases](https://github.com/sam46/UT4ReplayBrowser/releases)

On Windows, run the downloaded file. Requires .NET Framework 4.8.

The app checks for updates at startup and every 24 hours. When a new version is available, click **Update** in the top bar to install it and restart automatically.

<details>
<summary>Linux setup on Ubuntu 24.04</summary>

Run these commands in your download folder with X11 or XWayland available.

```bash
sudo apt-get install libgdiplus ca-certificates-mono fonts-dejavu-core xdg-utils
tar -xzf UT4ReplayBrowser-linux-x64.tar.gz
./UT4ReplayBrowser
```

</details>

## Play a match

- **Saved matches** — Close UT4 first. In **Replays → Saved matches**, double-click a match or select **Play locally**. The browser launches UT4 and plays your backup, even if the cloud copy is gone. Keep UT4 in front while it starts.
- **Public matches** — In **Replays → Public matches**, select a match and click **Copy play command**. At the UT4 main menu, press `~` to open the console, paste with `Ctrl+V` and press `Enter`.

On Linux, or if local playback doesn’t start automatically, use **Copy play command** in the **Local replay** window and follow the same console steps.

![Public matches with the selected match’s players and Copy play command button](screenshots/replays.png)

## Backups

For one recording, select a finished match and click **Back up this match**.

For multiple matches, open **Backup**. Choose **Only my games** or filter by player, game mode or server. The preview shows which matches meet all checked criteria. Leave every box unchecked to include all finished public matches.

- **Back up once** saves matching games from the current list.
- **Enable automatic backups** checks every five minutes. While enabled, **×** minimizes the browser and backups keep running. To quit, choose **Exit** from the Windows tray menu or the **Backup** page on Linux.

![Match Backups preview with player and server filters applied](screenshots/backups.png)

[Developer guide](DEVELOPMENT.md) · [SHA-256 checksums](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/SHA256SUMS.txt)
