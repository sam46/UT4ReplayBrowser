# UT4 Replay Browser

Find matches by player, server or map and save replays before they disappear from the public list. Playback requires Unreal Tournament 4 (build 3525360).

**Download** · [Windows (.exe)](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser.exe) · [Linux x64 (.tar.gz)](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser-linux-x64.tar.gz) · [All releases](https://github.com/sam46/UT4ReplayBrowser/releases)

On Windows, run the downloaded file with .NET Framework 4.8. To play backups in a running game, click **Install ReplaySource** in the top bar or under **Updates**. The plugin is included. If UT4 is open, restart it once.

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

| Match | In the replay browser |
| --- | --- |
| **Public matches** | Select a match and click **Copy play command**. |
| **Locally saved matches** with ReplaySource plugin | Double-click the match to copy its command. Keep the browser running. |
| **Locally saved matches** without ReplaySource plugin | Close UT4, select a match and click **Play locally**. If it doesn’t start, copy the command from **Local replay**. |

**To run a copied command**, press `~` at the UT4 main menu, paste with `Ctrl+V`, then press `Enter`. Use `disconnect` in the console to return to the game's main menu (if the in-game match player got stuck/froze).

![Public matches with the selected match’s players and Copy play command button](screenshots/replays.png)

## Backups

For one recording, select a finished match and click **Back up this match**.

For multiple matches, open **Backup**. Choose **Only my games** or filter by player, game mode or server. The preview shows which matches meet all checked criteria. Leave every box unchecked to include all finished public matches.

- **Back up once** saves matching games from the current list.
- **Enable automatic backups** checks every five minutes while the app is running, including in the Windows tray.

![Match Backups preview with player and server filters applied](screenshots/backups.png)

[Developer guide](DEVELOPMENT.md) · [SHA-256 checksums](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/SHA256SUMS.txt)
