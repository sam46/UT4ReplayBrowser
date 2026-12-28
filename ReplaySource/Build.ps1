param([string]$GameRoot,[switch]$Test)
$ErrorActionPreference='Stop'
$compatible=3525109
if ($GameRoot) {
    $bin=Join-Path $GameRoot 'Engine\Binaries\Win64'
    $info=Get-Content -Raw -LiteralPath (Join-Path $bin 'UE4-Win64-Shipping.modules') | ConvertFrom-Json
    if ($info.Changelist -ne 3525360 -or $info.CompatibleChangelist -ne $compatible) { throw 'Expected UT4 Win64 build 3525360' }
}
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
    # Only the names of imported functions and data are required to link.
    foreach ($name in 'Core','Engine') {
        $def=Join-Path $PSScriptRoot "$name.def"
        if ($GameRoot) {
            $dll="UE4-$name-Win64-Shipping.dll"
            $exports=& "$compiler\dumpbin.exe" /nologo /exports (Join-Path $bin $dll)
            if ($LASTEXITCODE) {throw "Cannot read exports from $dll"}
            $symbols=@($exports | ForEach-Object {if ($_ -match '^\s*\d+\s+\w+\s+\w+\s+(\?\S+)') {$Matches[1]}})
            foreach ($line in Get-Content -LiteralPath $def) {
                if ($line.StartsWith('?') -and $symbols -cnotcontains $line.Split(' ')[0]) {throw "Missing $line in $dll"}
            }
        }
        & "$compiler\lib.exe" /nologo /machine:x64 "/def:$def" "/out:$name.lib"
        if ($LASTEXITCODE) {throw "Cannot build import library for $name"}
    }
    $target=Join-Path $output 'UE4-ReplaySource-Win64-Shipping.dll'
    # UE4's Windows module loader expects its compatible changelist in resource 191.
    ('191 RCDATA { "' + $compatible + '", 0 }') | Set-Content -LiteralPath Module.rc -Encoding Ascii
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
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $file=[IO.File]::Create((Join-Path $build '..\ReplaySource-Win64.zip'))
    try {
        $zip=[IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in 'ReplaySource.uplugin','Binaries/Win64/UE4-ReplaySource-Win64-Shipping.dll') {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $plugin $entry),"ReplaySource/$entry")
            }
        } finally { $zip.Dispose() }
    } finally { $file.Dispose() }
    Get-FileHash -LiteralPath $target
} finally { Pop-Location }
