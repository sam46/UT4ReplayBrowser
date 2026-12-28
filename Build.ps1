param([switch]$Test,[string]$Version)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
    $options = @('/nologo','/codepage:65001','/optimize+','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll')
    $sources = @('UT4Replays.cs','ReplayArchive.cs','BackupTab.cs','MatchDetails.cs','MatchPanel.cs','LibraryIndex.cs','Retention.cs','RetentionTab.cs','Platform.cs','BackupFilters.cs','BackupControls.cs')
    $sources += @('BackupPreview.cs','NetworkActivity.cs','ReplayAvailability.cs','ShockCombos.cs')
    $sources += @('LocalReplayServer.cs','PlaybackProfile.cs','LocalPlayback.cs','Favorites.cs','Updates.cs','LauncherStyle.cs')
    $sources+='ReplaySourceInstaller.cs'
    & .\ReplaySource\Build.ps1 -Test:$Test
    $options+=@('/resource:dist\ReplaySource\ReplaySource.uplugin,ReplaySource.uplugin',
        '/resource:dist\ReplaySource\Binaries\Win64\UE4-ReplaySource-Win64-Shipping.dll,ReplaySource.dll')
    if ($env:GITHUB_REF -clike 'refs/tags/v*') { $Version=$env:GITHUB_REF.Substring('refs/tags/v'.Length) }
    if ($Version) {
        if ($Version -cnotmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z') {throw 'Expected a numeric release version'}
        [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'dist'))
        ('[assembly: System.Reflection.AssemblyVersion("{0}")]' -f $Version) | Set-Content -LiteralPath dist\ReleaseVersion.cs -Encoding ASCII
        $sources+='dist\ReleaseVersion.cs'
    }
    & $compiler @options /target:winexe /out:UT4ReplayBrowser.exe @sources
    if ($LASTEXITCODE) { throw 'Application build failed' }
    if ($Test) {
        & $compiler @options /target:exe /main:ArchiveTests /out:ArchiveTests.exe @sources ArchiveTests.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        & .\ArchiveTests.exe
        if ($LASTEXITCODE) { throw 'Archive tests failed' }
        & powershell.exe -NoProfile -NonInteractive -STA -File .\Test-Replays.ps1
        if ($LASTEXITCODE) { throw 'Browser tests failed' }
    }
    Get-FileHash -Algorithm SHA256 -LiteralPath .\UT4ReplayBrowser.exe
} finally { Pop-Location }
