#Requires -Version 7.2
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Build the Windows release on Windows x64.' }
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$tools = Join-Path $root '.tools'
$artifacts = Join-Path $root 'artifacts'
$dotnet = Join-Path $tools 'dotnet\dotnet.exe'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (Test-Path -LiteralPath $dotnet) {
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    $env:DOTNET_CLI_HOME = $tools
    $env:NUGET_PACKAGES = Join-Path $tools 'nuget'
} else {
    $dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
}

function Get-SnatchCompiler {
    $archive = Join-Path $tools 'nsis.zip'
    $compiler = Join-Path $tools 'nsis-3.13\Bin\makensis.exe'
    $expected = 'BA63DFFC4410EE89193E1CB5A41989991BD77C61068DA17E3156D136B7B0B3D8'
    if (-not (Test-Path -LiteralPath $archive)) {
        # Some mirrors send an HTML landing page with HTTP 200. Cache only the pinned ZIP.
        $candidate = Join-Path $work 'nsis.zip'
        foreach ($source in 'downloads', 'pilotfiber.dl', 'netix.dl', 'deac-ams.dl', 'master.dl') {
            $url = "https://$source.sourceforge.net/project/nsis/NSIS%203/3.13/nsis-3.13.zip"
            try {
                & curl.exe --fail --silent --show-error --location --proto '=https' --max-time 45 --output $candidate $url
                if ($LASTEXITCODE -eq 0 -and (Get-FileHash -LiteralPath $candidate).Hash -eq $expected) {
                    Move-Item -LiteralPath $candidate -Destination $archive
                    break
                }
            } catch { Write-Warning $_.Exception.Message }
            Write-Warning "Could not verify NSIS from $source.sourceforge.net. Trying another mirror."
        }
        if (-not (Test-Path -LiteralPath $archive)) { throw 'No verified NSIS 3.13 archive was available.' }
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $expected) {
        throw "Unexpected NSIS archive checksum. Inspect $archive before retrying."
    }
    Expand-Archive -LiteralPath $archive -DestinationPath $tools -Force
    return $compiler
}

function Copy-SnatchRuntimeNotices([string] $stage) {
    $notices = New-Item -ItemType Directory -Path (Join-Path $stage 'Licenses')
    $deps = Get-Content -LiteralPath (Join-Path $stage 'Snatch.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $assets = Get-Content -LiteralPath 'src\Snatch\obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $sdkPacks = Join-Path (Split-Path -Parent $dotnet) 'packs'
    $roots = @($assets.packageFolders.Keys) + $sdkPacks
    foreach ($runtime in 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') {
        $id = "$runtime.Runtime.win-x64"
        $key = $deps.libraries.Keys | Where-Object { $_ -like "runtimepack.$id/*" } | Select-Object -First 1
        if (-not $key) { throw "Missing runtime pack $id." }
        $version = $key.Split('/')[1]
        $package = $roots | ForEach-Object { Join-Path $_ "$id\$version" } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $package) { throw "Could not locate the license for $id $version." }
        $license = Get-ChildItem -LiteralPath $package -File | Where-Object Name -Match '^LICENSE(\.txt)?$' | Select-Object -First 1
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $notices "$runtime.LICENSE.txt")
        $other = Join-Path $package 'THIRD-PARTY-NOTICES.TXT'
        if (Test-Path -LiteralPath $other) {
            Copy-Item -LiteralPath $other -Destination (Join-Path $notices "$runtime.THIRD-PARTY-NOTICES.txt")
        }
    }
    Copy-Item -LiteralPath "$tools\nsis-3.13\COPYING" -Destination (Join-Path $notices 'NSIS-COPYING.txt')
}

function Write-SnatchPackages([string] $stage, [string] $compiler) {
    $files = Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Sort-Object FullName
    $size = [int][Math]::Ceiling(($files | Measure-Object -Property Length -Sum).Sum / 1KB)
    $version = ([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup.Version
    $zip = Join-Path $work 'Snatch-Portable-x64.zip'
    $setup = Join-Path $work 'Snatch-Setup-x64.exe'
    $manifest = Join-Path $work 'UninstallFiles.nsh'
    $removeCommands = [Collections.Generic.List[string]]::new()
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    $epoch = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    try {
        foreach ($item in $files) {
            $relative = [IO.Path]::GetRelativePath($stage, $item.FullName)
            if ($relative -notmatch '^[\w .\\-]+$' -or $relative -eq 'portable.flag') {
                throw "Unexpected release filename $relative"
            }
            $removeCommands.Add('Delete "$INSTDIR\' + $relative + '"')
            $entry = $archive.CreateEntry($relative.Replace('\', '/'))
            $entry.LastWriteTime = $epoch
            $source = $item.OpenRead()
            try {
                $destination = $entry.Open()
                try { $source.CopyTo($destination) }
                finally { $destination.Dispose() }
            } finally { $source.Dispose() }
        }
        $archive.CreateEntry('portable.flag').LastWriteTime = $epoch
    } finally {
        $archive.Dispose()
    }
    foreach ($dir in (Get-ChildItem -LiteralPath $stage -Directory -Recurse | Sort-Object FullName -Descending)) {
        $removeCommands.Add('RMDir "$INSTDIR\' + [IO.Path]::GetRelativePath($stage, $dir.FullName) + '"')
    }
    Set-Content -LiteralPath $manifest -Value $removeCommands -Encoding utf8BOM
    & $compiler /V2 /WX /INPUTCHARSET UTF8 "/DVERSION=$version" "/DSIZE_KB=$size" "/DAPP_DIR=$stage" "/DSETUP_DEST=$setup" "/DUNINSTALL_LIST=$manifest" "$PSScriptRoot\Snatch.nsi"
    if ($LASTEXITCODE) { throw "NSIS exited with $LASTEXITCODE." }
    $app = Join-Path $artifacts 'app'
    if (Test-Path -LiteralPath (Join-Path $app 'portable.flag')) { throw 'Move the existing portable copy out of artifacts\app first.' }
    New-Item -Path $app -ItemType Directory -Force | Out-Null
    Get-ChildItem -LiteralPath $stage | Copy-Item -Destination $app -Recurse -Force
    Copy-Item -LiteralPath $zip, $setup -Destination $artifacts -Force
    $sums = foreach ($file in $zip, $setup) {
        (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($file)
    }
    Set-Content -LiteralPath "$artifacts\SHA256SUMS.txt" -Value $sums -Encoding ascii
    Write-Host "Built unsigned x64 packages in $artifacts"
    $sums
}

New-Item -ItemType Directory -Path $tools, $artifacts -Force | Out-Null
$work = Join-Path $tools ('release-' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'app'
Push-Location -LiteralPath $root
try {
    & $dotnet run --project tests/Snatch.Tests -c Release
    if ($LASTEXITCODE) { throw "Tests exited with $LASTEXITCODE." }
    & $dotnet publish src/Snatch/Snatch.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $stage
    if ($LASTEXITCODE) { throw "Publish exited with $LASTEXITCODE." }
    $compiler = Get-SnatchCompiler
    # A new icon path prevents Windows from reusing its cached purple Snatch.exe icon.
    Copy-Item -LiteralPath 'src\Snatch\Assets\Snatch.ico' -Destination "$stage\Snatch-Birch.ico"
    Copy-Item -LiteralPath 'LICENSE', 'README.md', 'CHANGELOG.md', 'RELEASE_NOTES.md', 'THIRD_PARTY_NOTICES.md', 'SECURITY.md', 'ARCHITECTURE.md', 'CONTRIBUTING.md' -Destination $stage
    Copy-Item -LiteralPath 'RELEASE_NOTES.md' -Destination $artifacts -Force
    $docs = New-Item -ItemType Directory -Path (Join-Path $stage 'docs')
    Copy-Item -LiteralPath 'docs\BROWSERS.md', 'docs\TESTING.md', 'docs\PERFORMANCE.md' -Destination $docs.FullName
    $images = New-Item -ItemType Directory -Path (Join-Path $docs.FullName 'images')
    foreach ($name in 'icon', 'settings', 'menu', 'progress', 'completion', 'tray', 'naming', 'about', 'error') {
        Copy-Item -LiteralPath "docs\images\$name.png" -Destination $images.FullName
    }
    $fixture = New-Item -ItemType Directory -Path (Join-Path $stage 'tests\FixtureServer') -Force
    Copy-Item -LiteralPath 'tests\FixtureServer\README.md' -Destination $fixture.FullName
    Copy-SnatchRuntimeNotices $stage
    Write-SnatchPackages $stage $compiler
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $work) {
        $target = Get-Item -LiteralPath $work -Force
        if ($target.Parent.FullName -eq $tools -and $target.Name -match '^release-[a-f0-9]{32}$' -and -not $target.LinkType) {
            Remove-Item -LiteralPath $target.FullName -Recurse -Force
        }
    }
}
