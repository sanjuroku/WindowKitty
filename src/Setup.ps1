# Installation, removal and start with Windows. Everything works without administrator rights.

$ProgramItems = 'WindowKitty-uninstall.cmd', 'LICENSE', 'src', 'assets', 'locales'
$Launcher = Join-Path $InstallDir 'WindowKitty.vbs'
$DataFiles = $SettingsFile, $GpuExcludeFile, $FullscreenFile, $IgnoreFile, $OwnSettingsFile, $ExtraFoldersFile, $WindowStateFile, $WindowSizeFile, $LogFile, $BackupDir
$StartMenuShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
$StartupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) "$AppName.lnk"
$UninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppId"

function Test-AutoStart { Test-Path -LiteralPath $StartupShortcut }

function Set-AutoStart([bool]$Enabled) {
    if ($Enabled) { New-Shortcut $StartupShortcut } else { Remove-Files $StartupShortcut }
}

function New-Shortcut([string]$Path) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($Path)
    $shortcut.TargetPath = "$env:SystemRoot\System32\wscript.exe"
    $shortcut.Arguments = "`"$Launcher`""
    $shortcut.IconLocation = "$InstallDir\assets\icon.ico"
    $shortcut.Save()
}

function Remove-Files([string[]]$Paths) {
    $Paths | Where-Object { Test-Path -LiteralPath $_ } | Remove-Item -Recurse -Force
}

# Stops the installed and the portable copy.
function Stop-Watcher {
    Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" | Where-Object {
        $_.ProcessId -ne $PID -and $_.CommandLine -like '*-Watch*' -and (Test-PathMatch $_.CommandLine "$InstallDir\", "$RootDir\")
    } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force; Wait-Process -Id $_.ProcessId -Timeout 5 -ErrorAction SilentlyContinue }
}

# Shown under "Installed apps" in the Windows settings
function Register-Uninstaller {
    $null = New-Item -Path $UninstallKey -Force
    $values = @{
        DisplayName     = $AppName
        DisplayVersion  = $AppVersion
        DisplayIcon     = "$InstallDir\assets\icon.ico"
        InstallLocation = $InstallDir
        UninstallString = "`"$InstallDir\WindowKitty-uninstall.cmd`""
    }
    foreach ($name in $values.Keys) { Set-ItemProperty -Path $UninstallKey -Name $name -Value $values[$name] }
}

# Installs or updates the tool. Settings are kept, also those of portable use.
function Install-App {
    Write-Host $Strings.Installing
    Stop-Watcher
    if ($RootDir -ne $InstallDir) {
        $null = New-Item -ItemType Directory -Path $InstallDir -Force
        Remove-Files "$InstallDir\src", "$InstallDir\assets", "$InstallDir\locales"
        $ProgramItems | ForEach-Object { Copy-Item -LiteralPath "$RootDir\$_" -Destination $InstallDir -Recurse -Force }
        Copy-Item -LiteralPath "$RootDir\WindowKitty-portable.vbs" -Destination $Launcher -Force
        if (-not $IsInstalled) { $DataFiles | Where-Object { Test-Path -LiteralPath $_ } | Copy-Item -Destination $InstallDir -Recurse -Force }
        Get-ChildItem -LiteralPath $InstallDir -Recurse -File | Unblock-File
    }
    New-Shortcut $StartMenuShortcut
    if (-not $IsInstalled) { Set-AutoStart $true }
    Register-Uninstaller
    Start-Process "$env:SystemRoot\System32\wscript.exe" -ArgumentList "`"$Launcher`""
    Write-Host ($Strings.Installed -f $AppName) -ForegroundColor Green
}

# Returns how many values could not be restored, e.g. of running games.
function Restore-AllGames {
    Restore-WindowedConfig -All
    $null = Set-GpuPreference (Get-HighPerformancePaths) -Undo
    (Get-WindowState).Count
}

function Uninstall-App {
    $restore = (Read-Host $Strings.AskRestore) -notmatch '^\s*n'
    Stop-Watcher
    $remaining = if ($restore) { Restore-AllGames } else { (Get-WindowState).Count }
    Remove-Files $StartMenuShortcut, $StartupShortcut, $UninstallKey, $Launcher
    Remove-Files ($ProgramItems | ForEach-Object { "$InstallDir\$_" })
    if ($restore -and -not $remaining) {
        Remove-Files $DataFiles
        if (-not (Get-ChildItem -LiteralPath $InstallDir -Force)) { Remove-Files $InstallDir }
    }
    Write-Host ($Strings.Uninstalled -f $AppName) -ForegroundColor Green
    if ($remaining) { Write-Host ($Strings.OriginalsKept -f $WindowStateFile) -ForegroundColor Yellow }
}
