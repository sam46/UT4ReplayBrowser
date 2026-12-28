#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
[[ "$(uname -s)-$(uname -m)" == Linux-x86_64 ]] || { echo "Expected Linux x86-64" >&2; exit 1; }
mkdir -p dist
sources=(UT4Replays.cs ReplayArchive.cs BackupTab.cs MatchDetails.cs MatchPanel.cs LibraryIndex.cs Retention.cs RetentionTab.cs Platform.cs BackupFilters.cs BackupControls.cs)
sources+=(BackupPreview.cs NetworkActivity.cs ReplayAvailability.cs ShockCombos.cs)
sources+=(LocalReplayServer.cs PlaybackProfile.cs LocalPlayback.cs Favorites.cs Updates.cs LauncherStyle.cs)
sources+=(ReplaySourceInstaller.cs)
if [[ "${GITHUB_REF:-}" == refs/tags/v* ]]; then
    version="${GITHUB_REF#refs/tags/v}"
    [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || exit 1
    printf '[assembly: System.Reflection.AssemblyVersion("%s")]\n' "$version" > dist/ReleaseVersion.cs
    sources+=(dist/ReleaseVersion.cs)
fi
flags=(-optimize+ -codepage:65001 -r:System.Windows.Forms -r:System.Drawing -r:System.Net.Http -r:System.Web.Extensions)
mcs "${flags[@]}" -target:exe -out:dist/UT4ReplayBrowser.exe "${sources[@]}"
if [[ "${1:-}" == --test ]]; then
    mcs "${flags[@]}" -main:ArchiveTests -out:dist/ArchiveTests.exe "${sources[@]}" ArchiveTests.cs
    mono dist/ArchiveTests.exe
fi
binary=dist/UT4ReplayBrowser
mkbundle --simple --deps --config /etc/mono/config --machine-config /etc/mono/4.5/machine.config \
    -L /usr/lib/mono/4.5 -o "$binary" dist/UT4ReplayBrowser.exe \
    /usr/lib/mono/4.5/{I18N,I18N.West,Mono.Security}.dll
chmod +x "$binary"
[[ "$(head -c 4 "$binary")" == $'\x7fELF' ]] || { echo 'Expected an ELF executable' >&2; exit 1; }
cp -L /usr/share/doc/mono-runtime-common/copyright dist/Mono-LICENSE.txt
tar -czf dist/UT4ReplayBrowser-linux-x64.tar.gz -C dist UT4ReplayBrowser Mono-LICENSE.txt
if [[ "${1:-}" == --test ]]; then
    temp="$(mktemp -d)"
    trap 'rm -rf -- "$temp"' EXIT
    tar -xzf dist/UT4ReplayBrowser-linux-x64.tar.gz -C "$temp"
    cd "$temp"
    export HOME="$temp" XDG_DATA_HOME="$temp/data" XDG_CONFIG_HOME="$temp/config"
    timeout 40s xvfb-run -a ./UT4ReplayBrowser --smoke-test | tee smoke.log
    grep -Fq "Offline desktop smoke test passed." smoke.log
fi
