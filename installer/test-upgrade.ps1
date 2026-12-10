<#
.SYNOPSIS
  Tests installing, upgrading and uninstalling with the UpgradeTest installers (build.ps1 -UpgradeTest), silently, without
  touching a real install: everything it creates is named "Stowdeck UpgradeTest", and Start with Windows is a scratch key.

.DESCRIPTION
  1. Starts from a copy as install.cmd leaves it, made of dummy files (never copied from a real install: a real installer's
     unins000.exe and .dat would uninstall the real app), plus a Start menu shortcut and a Start with Windows value.
  2. Installs -Older over it (desktop shortcut ticked), then upgrades to -Newer, checking files, shortcuts, the Settings > Apps
     entry, Start with Windows and the version line each time.
  3. Uninstalls with the uninstaller the test AppId's own Settings > Apps entry names, after checking it's in the test folder.
  4. Checks the data in %APPDATA%\Stowdeck and the real install in %LOCALAPPDATA%\Programs\Stowdeck didn't change.
  Stowdeck must not be running (setup won't run while it is). Exit code: the number of failed checks.

.EXAMPLE
  installer\build.ps1 -UpgradeTest -SetupVersion 2.1.0; installer\build.ps1 -UpgradeTest
  installer\test-upgrade.ps1 -Older installer\out\test\Stowdeck-2.1.0-setup-UPGRADETEST.exe -Newer installer\out\test\Stowdeck-2.2.0-setup-UPGRADETEST.exe
#>
param([Parameter(Mandatory)] [string]$Older, [Parameter(Mandatory)] [string]$Newer)
$ErrorActionPreference = 'Stop'
$TestAppId = '{A1C28E39-BB0E-4B47-A233-14000BC590A9}' # the UpgradeTest AppId in Stowdeck.iss
$T = Join-Path $env:LOCALAPPDATA 'Programs\Stowdeck UpgradeTest'
$Real = Join-Path $env:LOCALAPPDATA 'Programs\Stowdeck'
$StartLnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Stowdeck UpgradeTest.lnk'
$DeskLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Stowdeck UpgradeTest.lnk'
$UninstKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$($TestAppId)_is1"
$ScratchKey = 'HKCU:\Software\Stowdeck UpgradeTest'
$RunKey = "$ScratchKey\Run"
$Data = Join-Path $env:APPDATA 'Stowdeck'
$Logs = Join-Path ([IO.Path]::GetTempPath()) "stowdeck-upgrade-test-$(Get-Date -Format yyyyMMdd-HHmmss)"
$shell = New-Object -ComObject WScript.Shell
$env:STOWDECK_SKIP_MIGRATION = '1' # --version must not move data from the app's old name
$script:fails = 0

function Check($ok, $what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:fails++ } }
function Version-Of($setup) { if ((Split-Path -Leaf $setup) -match '^Stowdeck-(\d+\.\d+\.\d+)-setup-UPGRADETEST\.exe$') { $Matches[1] } else { throw "Not an UpgradeTest installer: $setup" } }
function State($dir) { if (Test-Path $dir) { Get-ChildItem -Force -Recurse $dir -File | ForEach-Object { "$($_.FullName) $($_.Length) $($_.LastWriteTimeUtc.Ticks)" } } }
function Target($lnk) { if (Test-Path $lnk) { $shell.CreateShortcut($lnk).TargetPath } }
function Setup($exe, $extra, $name) {
    $p = Start-Process -FilePath $exe -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$Logs\$name.log") + $extra) -PassThru -Wait
    $p.ExitCode
}
function Check-Installed($version) {
    $files = @(Get-ChildItem -Force $T | ForEach-Object Name | Sort-Object)
    "  files: $($files -join ', ')"
    Check (-not ($files | Where-Object { $_ -in 'Stowdeck.dll', 'Stowdeck.pdb', 'Stowdeck.deps.json', 'Stowdeck.runtimeconfig.json' })) 'install.cmd''s framework-dependent files are gone'
    Check ((Get-Item "$T\Stowdeck.exe").Length -gt 50MB) 'Stowdeck.exe is the self-contained single file'
    Check ((Get-Content -Raw "$T\.stowdeck-install") -match "Stowdeck-$([regex]::Escape($version))-setup\.exe") 'the install marker is written'
    Check ((Target $StartLnk) -eq "$T\Stowdeck.exe") 'Start menu shortcut'
    Check ((Target $DeskLnk) -eq "$T\Stowdeck.exe") 'desktop shortcut (ticked at install)'
    $e = Get-ItemProperty $UninstKey
    $n = @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty | Where-Object { $_.DisplayName -eq 'Stowdeck UpgradeTest' }).Count
    Check ($e.DisplayVersion -eq $version -and $e.DisplayIcon -eq "$T\Stowdeck.exe" -and $n -eq 1) "one Settings > Apps entry, $($e.DisplayName) $($e.DisplayVersion), with the app's icon"
    Check ((Get-ItemProperty $RunKey -ErrorAction SilentlyContinue).Stowdeck -eq "`"$T\Stowdeck.exe`" --startup") 'Start with Windows entry kept'
    $line = (& "$T\Stowdeck.exe" --version | Out-String).Trim() # piped, so PowerShell waits for the GUI-subsystem exe
    Check ($line -match '^Stowdeck \d+\.\d+\.\d+ ') "version line: $line"
}

# ---- refuse anything that could reach a real install
$oldVersion = Version-Of $Older; $newVersion = Version-Of $Newer
foreach ($leftover in @($T, $StartLnk, $DeskLnk, $UninstKey, $ScratchKey)) { if (Test-Path $leftover) { throw "Leftover from an earlier test, remove it first: $leftover" } }
if (Get-Process Stowdeck -ErrorAction SilentlyContinue) { throw 'Stowdeck is running: setup won''t run while it is. Close it first.' }
New-Item -ItemType Directory $Logs | Out-Null
$dataBefore = State $Data | Where-Object { $_ -notmatch '\\(logs|cache)\\|error\.log' }
$realBefore = State $Real

# ---- starting point: dummy files as install.cmd leaves them, its shortcut, and Start with Windows (scratch key)
New-Item -ItemType Directory $T | Out-Null
foreach ($f in 'Stowdeck.exe', 'Stowdeck.dll', 'Stowdeck.pdb', 'Stowdeck.deps.json', 'Stowdeck.runtimeconfig.json') { Set-Content -LiteralPath "$T\$f" -Value 'dummy' }
Set-Content -LiteralPath "$T\.stowdeck-install" -Value '{"installedAt": "test"}'
$s = $shell.CreateShortcut($StartLnk); $s.TargetPath = "$T\Stowdeck.exe"; $s.Save()
New-Item -Force $RunKey | Out-Null
Set-ItemProperty $RunKey -Name 'Stowdeck' -Value "`"$T\Stowdeck.exe`" --startup"

"1. Install $oldVersion over an install.cmd-style copy, desktop shortcut ticked"
Check ((Setup $Older @('/TASKS="desktopicon"') "install-$oldVersion") -eq 0) 'setup succeeded'
Check-Installed $oldVersion

"`n2. Upgrade to $newVersion"
Check ((Setup $Newer @() "install-$newVersion") -eq 0) 'setup succeeded'
Check-Installed $newVersion

"`n3. Uninstall"
$unins = (Get-ItemProperty $UninstKey).UninstallString.Trim('"')
if ((Split-Path -Parent $unins) -ne $T) { throw "The test entry's uninstaller isn't in the test folder: $unins" }
$p = Start-Process -FilePath $unins -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$Logs\uninstall.log" -PassThru -Wait
for ($i = 0; $i -lt 60 -and ((Test-Path $UninstKey) -or (Test-Path $T)); $i++) { Start-Sleep -Milliseconds 500 }
Check ($p.ExitCode -eq 0) 'uninstaller succeeded'
Check (-not (Test-Path $T)) 'program folder removed'
Check (-not (Test-Path $StartLnk) -and -not (Test-Path $DeskLnk)) 'shortcuts removed'
Check (-not (Test-Path $UninstKey)) 'Settings > Apps entry removed'
Check ($null -eq (Get-ItemProperty $RunKey -ErrorAction SilentlyContinue).Stowdeck) 'Start with Windows entry removed'
Check ((Get-Content -Raw "$Logs\uninstall.log").Contains("are kept, in:")) 'says where the data is kept'

"`n4. Nothing else touched"
Check ($null -eq (Compare-Object @($dataBefore) @(State $Data | Where-Object { $_ -notmatch '\\(logs|cache)\\|error\.log' }))) '%APPDATA%\Stowdeck unchanged'
Check ($null -eq (Compare-Object @($realBefore) @(State $Real))) 'the real install unchanged'
Remove-Item -Recurse -Force $ScratchKey -ErrorAction SilentlyContinue

"`n$(if ($script:fails) { "$($script:fails) check(s) FAILED" } else { 'All checks passed.' }) Logs: $Logs"
exit $script:fails
