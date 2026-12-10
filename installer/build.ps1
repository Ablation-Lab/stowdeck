<#
.SYNOPSIS
  Builds the three release downloads from a clean working tree, into installer\out:
    Stowdeck-<version>-setup.exe     the installer (Inno Setup 6), per user, no admin rights
    Stowdeck-<version>-portable.zip  Stowdeck.exe, README-portable.txt and LICENSE.txt
    Stowdeck.exe                     the self-contained single-file exe on its own
  All three carry the same Stowdeck.exe, published exactly as the v2.1.0 release was (self-contained, single file, native
  libraries inside, compressed). Prints each file's size and SHA-256, and stops if any of them, or the app's own code inside
  the exe, contains this PC's user name, computer name, a user-profile path, an email address or a pattern from
  .privacy\patterns.txt.

.PARAMETER UpgradeTest
  Builds only installer\out\test\Stowdeck-<version>-setup-UPGRADETEST.exe (kept apart from the real downloads), an
  installer for testing install, upgrade and uninstall with installer\test-upgrade.ps1: its own AppId,
  program folder, shortcut names and Start with Windows key (all ending "UpgradeTest"), so it never touches a real install.
  Never ship it.
.PARAMETER SetupVersion
  With -UpgradeTest only: the version the test installer reports (to test an upgrade from an older version).
.PARAMETER AllowDirty
  Builds even with uncommitted changes, for trying changes to the installer. Never for a release.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\build.ps1
#>
param([switch]$UpgradeTest, [string]$SetupVersion = '', [switch]$AllowDirty)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $PSScriptRoot 'out'
$csproj = Join-Path $root 'src\Stowdeck\Stowdeck.csproj'

$version = ([xml](Get-Content -Raw $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "The version in Stowdeck.csproj ('$version') doesn't look like 1.2.3." }
if ($SetupVersion -and -not $UpgradeTest) { throw '-SetupVersion is only for -UpgradeTest builds.' }
if ($SetupVersion -and $SetupVersion -notmatch '^\d+\.\d+\.\d+$') { throw "-SetupVersion '$SetupVersion' doesn't look like 1.2.3." }
$setupVersion = if ($SetupVersion) { $SetupVersion } else { $version }

$dirty = git -C $root status --porcelain
if ($LASTEXITCODE) { throw 'git status failed: run this in a clone of the repository.' }
if ($dirty -and -not $AllowDirty) { throw "The working tree has uncommitted changes. Commit or stash them first (releases are built from a clean tree):`n$($dirty -join "`n")" }

$iscc = @($env:ISCC, "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isinfo.php, or set ISCC to its full path.' }

New-Item -ItemType Directory -Force $out | Out-Null
$pub = Join-Path $out 'publish'
if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }

# ---------------------------------------------------------------- the exe: the same publish settings as the v2.1.0 release
Write-Host "Publishing Stowdeck $version (self-contained, single file) ..."
# The build's own output goes under installer\out too (OutDir), so a copy of the app running from src\Stowdeck\bin can't block it.
$buildDir = Join-Path $out 'build'
if (Test-Path $buildDir) { Remove-Item -Recurse -Force $buildDir }
dotnet publish $csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true "-p:OutDir=$buildDir\" -o $pub --nologo -v quiet | Out-Host
if ($LASTEXITCODE) { throw 'dotnet publish failed.' }
$exe = Join-Path $pub 'Stowdeck.exe'
if (-not (Test-Path $exe)) { throw "Publish finished but $exe is missing." }
$made = @()

# ---------------------------------------------------------------- the installer
$defs = @("/DAppVer=$setupVersion", "/DSrcExe=$exe")
# Test installers go in their own folder, so one can never be mistaken for the real download.
$setupDir = if ($UpgradeTest) { Join-Path $out 'test' } else { $out }
$defs += "/O$setupDir"
if ($UpgradeTest) { $defs += '/DUpgradeTest=1' }
Write-Host 'Building the installer (Inno Setup) ...'
& $iscc /Q @defs (Join-Path $PSScriptRoot 'Stowdeck.iss') | Out-Host
if ($LASTEXITCODE) { throw 'Inno Setup failed.' }
$made += Join-Path $setupDir ("Stowdeck-$setupVersion-setup" + $(if ($UpgradeTest) { '-UPGRADETEST' } else { '' }) + '.exe')

if (-not $UpgradeTest) {
    # ------------------------------------------------------------ the single exe
    $single = Join-Path $out 'Stowdeck.exe'
    Copy-Item -LiteralPath $exe $single -Force
    $made += $single

    # ------------------------------------------------------------ the portable zip
    $zip = Join-Path $out "Stowdeck-$version-portable.zip"
    $stage = Join-Path $out 'portable-stage'
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    if (Test-Path $zip) { Remove-Item -Force $zip }
    New-Item -ItemType Directory $stage | Out-Null
    Copy-Item -LiteralPath $exe (Join-Path $stage 'Stowdeck.exe')
    $crlf = { param($text) ($text -replace "`r`n", "`n") -replace "`n", "`r`n" } # Notepad-friendly line endings
    $readme = (Get-Content -Raw (Join-Path $PSScriptRoot 'README-portable.txt')).Replace('{VERSION}', $version)
    [IO.File]::WriteAllText((Join-Path $stage 'README-portable.txt'), (& $crlf $readme), (New-Object Text.UTF8Encoding $false))
    [IO.File]::WriteAllText((Join-Path $stage 'LICENSE.txt'), (& $crlf (Get-Content -Raw (Join-Path $root 'LICENSE'))), (New-Object Text.UTF8Encoding $false))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    $made += $zip
}

# ---------------------------------------------------------------- nothing from this PC inside
# The exe's own code is compressed inside the single file, so the uncompressed app assembly it was built from is checked too,
# with the portable texts. Each file is searched as ASCII/UTF-8 and as UTF-16 (both byte alignments).
$patterns = @('[a-z]:\\users\\[^\\\x00]{2,}', '/c/users/', '[a-z0-9._%+-]+@(gmail|outlook|hotmail|yahoo|icloud|proton)\.[a-z]{2,}')
foreach ($word in @($env:USERNAME, $env:COMPUTERNAME) | Where-Object { $_ }) {
    # A name shorter than 5 characters is usually an ordinary word (a PC called "NEW" matches "New session"): too common to check.
    if ($word.Length -ge 5) { $patterns += '(^|[^a-z0-9])' + [regex]::Escape($word) + '([^a-z0-9]|$)' }
    else { Write-Warning "Not checking for '$word' (this PC's user or computer name): shorter than 5 characters, so it matches ordinary words." }
}
$private = Join-Path $root '.privacy\patterns.txt'
if (Test-Path $private) { $patterns += Get-Content $private | Where-Object { $_.Trim() -and -not $_.TrimStart().StartsWith('#') } }
else { Write-Warning '.privacy\patterns.txt not found: only the generic patterns and this PC''s user and computer names are checked.' }
$appDll = Join-Path $root 'src\Stowdeck\obj\Release\net10.0-windows\win-x64\Stowdeck.dll'
$scan = @($made) + @($appDll) + @(if (-not $UpgradeTest) { Get-ChildItem (Join-Path $out 'portable-stage') -Filter *.txt | ForEach-Object FullName })
$latin = [Text.Encoding]::GetEncoding(28591)
$found = @()
foreach ($file in $scan) {
    $bytes = [IO.File]::ReadAllBytes($file)
    $texts = @($latin.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
    if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
    foreach ($p in $patterns) {
        foreach ($t in $texts) {
            if ([regex]::IsMatch($t, $p, 'IgnoreCase')) { $found += "$(Split-Path -Leaf $file): matches a private pattern"; break }
        }
    }
}
if ($found) { throw "Personal information found, so these files must not be published:`n$(($found | Select-Object -Unique) -join "`n")" }
Write-Host "Privacy check: $($scan.Count) files clean ($($patterns.Count) patterns)."

# ---------------------------------------------------------------- what was made
Write-Host ''
Write-Host "Stowdeck $version, built from commit $(git -C $root rev-parse --short HEAD)$(if ($dirty) { ' (with uncommitted changes: not for release)' }):"
foreach ($file in $made) {
    $item = Get-Item -LiteralPath $file
    '{0,-42} {1,12:N0} bytes  SHA-256 {2}' -f $item.Name, $item.Length, (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() | Write-Host
}
