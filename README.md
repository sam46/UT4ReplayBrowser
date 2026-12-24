# UT4 Replay Browser

Find, search and back up Unreal Tournament 4 replays for build 3525360. You can browse matches with the game closed. Playback requires UT4.

**note**: I haven't yet found a way to play back a locally saved match once it's no longer available on the original cloud server.
That's a work in progress still.

## Download and run

### Windows

1. Download [latest UT4ReplayBrowser.exe](https://github.com/sam46/UT4ReplayBrowser/releases/latest/download/UT4ReplayBrowser.exe) from the GitHub [Releases](https://github.com/sam46/UT4ReplayBrowser/releases) tab.
2. Save it in a folder you can write to, then run it. No installer is needed.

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


### Replay status legend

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
