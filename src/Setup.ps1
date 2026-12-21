# Start with Windows, and the move from an installed older version.

$Launcher = Join-Path $RootDir "$AppName.exe"
$StartupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) "$AppName.lnk"
$DataFiles = $SettingsFile, $GpuExcludeFile, $FullscreenFile, $IgnoreFile, $OwnSettingsFile, $ExtraFoldersFile, $WindowStateFile, $WindowSizeFile, $LogFile, $BackupDir

# Up to 1.3.2 the tool could be installed.
$OldDir = Join-Path $env:LOCALAPPDATA $AppId
$OldStartMenuShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
$OldUninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppId"

function Get-Shortcut([string]$Path) { (New-Object -ComObject WScript.Shell).CreateShortcut($Path) }

# Another copy of the tool may be the one that starts with Windows.
function Test-AutoStart { (Test-Path -LiteralPath $StartupShortcut) -and (Get-Shortcut $StartupShortcut).TargetPath -eq $Launcher }

function Set-AutoStart([bool]$Enabled) {
    if ($Enabled) {
        $shortcut = Get-Shortcut $StartupShortcut
        $shortcut.TargetPath = $Launcher
        $shortcut.Arguments = ''
        $shortcut.WorkingDirectory = ''
        $shortcut.IconLocation = "$Launcher,0"
        $shortcut.Save()
    } elseif (Test-AutoStart) { Remove-Files $StartupShortcut }
}

# The folder of the tool may have been moved.
function Repair-AutoStart {
    if ((Test-Path -LiteralPath $StartupShortcut) -and -not (Test-Path -LiteralPath (Get-Shortcut $StartupShortcut).TargetPath)) { Set-AutoStart $true }
}

function Remove-Files([string[]]$Paths) {
    $Paths | Where-Object { Test-Path -LiteralPath $_ } | Remove-Item -Recurse -Force
}

# Takes over the data of an installed older version and removes its program files. Its data stays there as a copy.
# This version may also have been put into the same folder.
function Import-OldInstallation {
    $programFiles = if ($RootDir -eq $OldDir) { 'WindowKitty.vbs', 'WindowKitty-uninstall.cmd' }
                    else { 'WindowKitty.vbs', 'LICENSE', 'assets', 'locales', 'src', 'WindowKitty-uninstall.cmd' }
    if (-not (Test-Path -LiteralPath "$OldDir\WindowKitty-uninstall.cmd") -or -not (Test-Path -LiteralPath "$OldDir\src\WindowKitty.ps1")) { return }
    Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" | Where-Object {
        $_.ProcessId -ne $PID -and $_.CommandLine -like '*-Watch*' -and (Test-PathMatch $_.CommandLine "$OldDir\src\")
    } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force; Wait-Process -Id $_.ProcessId -Timeout 5 -ErrorAction SilentlyContinue }

    $DataFiles | ForEach-Object { Join-Path $OldDir (Split-Path -Leaf $_) } | Where-Object { Test-Path -LiteralPath $_ } |
        Copy-Item -Destination $DataDir -Recurse -Force
    $script:Settings = Get-Settings
    Import-Strings
    if (Test-Path -LiteralPath $StartupShortcut) { Set-AutoStart $true }
    Remove-Files $OldStartMenuShortcut, $OldUninstallKey
    Remove-Files ($programFiles | ForEach-Object { "$OldDir\$_" })
    Write-Log "Moved from the installed version in $OldDir"
}

# Returns how many values could not be restored, e.g. of running games.
function Restore-AllGames {
    Restore-WindowedConfig -All
    $null = Set-GpuPreference (Get-HighPerformancePaths) -Undo
    (Get-WindowState).Count
}
