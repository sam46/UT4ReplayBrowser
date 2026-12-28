param([string]$GameRoot='E:\UnrealTournament',[switch]$Test)
$ErrorActionPreference='Stop'
$bin=Join-Path $GameRoot 'Engine\Binaries\Win64'
$info=Get-Content -Raw -LiteralPath (Join-Path $bin 'UE4-Win64-Shipping.modules') | ConvertFrom-Json
if ($info.Changelist -ne 3525360 -or $info.CompatibleChangelist -ne 3525109) { throw 'Expected UT4 Win64 build 3525360' }
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) {throw 'Install Visual Studio C++ desktop tools with a Windows SDK.'}
$vc=Join-Path $vs 'VC\Tools\MSVC'
$tools=(Get-ChildItem -Directory -LiteralPath $vc | Sort-Object Name -Descending | Select-Object -First 1).FullName
$compiler=Join-Path $tools 'bin\Hostx64\x64'
$kit=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$sdk=(Get-ChildItem -Directory -LiteralPath "$kit\Lib" | Where-Object {Test-Path -LiteralPath "$($_.FullName)\um\x64\kernel32.lib"} | Sort-Object Name -Descending | Select-Object -First 1).Name
if (!$sdk) { throw 'Windows SDK not found.' }
$build=Join-Path $PSScriptRoot '..\dist\ReplaySourceBuild'
$plugin=Join-Path $PSScriptRoot '..\dist\ReplaySource'
$output=Join-Path $plugin 'Binaries\Win64'
foreach ($folder in $build,$output) { [void][IO.Directory]::CreateDirectory($folder) }
Push-Location $build
try {
    $imports=@{
        Core='^\?\?0FStaticSelfRegisteringExec@@QEAA@P6|^\?\?1FStaticSelfRegisteringExec@@|^\?\?0FString@@QEAA@XZ|^\?\?1FString@@|^\?(GConfig|GEngineIni)@@|^\?(GetString|SetString|RemoveKey)@FConfigCacheIni@@|^\?Log@FOutputDevice@@QEAAXPEB_W@Z|^\?GetLog@FGenericPlatformOutputDevices@@|^\?Current@FEngineVersion@@|^\?GetChangelist@FEngineVersionBase@@'
        Engine='^\?Exec@UWorld@@'
    }
    foreach ($name in $imports.Keys) {
        $dll="UE4-$name-Win64-Shipping.dll"
        $exports=& "$compiler\dumpbin.exe" /nologo /exports (Join-Path $bin $dll)
        if ($LASTEXITCODE) {throw "Cannot read exports from $dll"}
        $symbols=foreach ($line in $exports) {
            if ($line -match '^\s*\d+\s+\w+\s+\w+\s+(\?\S+)') {
                $symbol=$Matches[1]
                if ($symbol -cmatch $imports[$name]) {
                    if ($symbol -cmatch '^\?(GConfig|GEngineIni)@@') {"$symbol DATA"} else {$symbol}
                }
            }
        }
        @("LIBRARY $dll","EXPORTS") + $symbols | Set-Content -LiteralPath "$name.def" -Encoding Ascii
        & "$compiler\lib.exe" /nologo /machine:x64 "/def:$name.def" "/out:$name.lib"
        if ($LASTEXITCODE) {throw "Cannot build import library for $name"}
    }
    $target=Join-Path $output 'UE4-ReplaySource-Win64-Shipping.dll'
    # UE4's Windows module loader expects its compatible changelist in resource 191.
    ('191 RCDATA { "' + $info.CompatibleChangelist + '", 0 }') | Set-Content -LiteralPath Module.rc -Encoding Ascii
    & "$kit\bin\$sdk\x64\rc.exe" /nologo Module.rc
    if ($LASTEXITCODE) { throw 'Module resource build failed' }
    $includes=@("/I$tools\include","/I$kit\Include\$sdk\ucrt")
    $libs=@("/LIBPATH:$tools\lib\x64","/LIBPATH:$kit\Lib\$sdk\ucrt\x64","/LIBPATH:$kit\Lib\$sdk\um\x64")
    & "$compiler\cl.exe" /nologo /LD /MT /std:c++17 /EHsc /W4 /WX /O2 /utf-8 @includes "$PSScriptRoot\ReplaySource.cpp" Module.res Core.lib Engine.lib /link "/OUT:$target" /IMPLIB:ReplaySource.lib @libs
    if ($LASTEXITCODE) { throw 'ReplaySource build failed' }
    if ($Test) {
        & "$compiler\cl.exe" /nologo /MT /std:c++17 /EHsc /W4 /WX /utf-8 @includes "$PSScriptRoot\Tests.cpp" /link /OUT:Tests.exe @libs
        if ($LASTEXITCODE) {throw 'ReplaySource test build failed'}
        & .\Tests.exe
        if ($LASTEXITCODE) {throw 'ReplaySource tests failed'}
    }
    Copy-Item -LiteralPath "$PSScriptRoot\ReplaySource.uplugin" -Destination $plugin
    Get-FileHash -LiteralPath $target
} finally { Pop-Location }
