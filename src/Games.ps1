# Finds installed games and manages their Windows GPU preference.

$GpuKeyPath = 'Software\Microsoft\DirectX\UserGpuPreferences'
$HighPerformanceValue = 'GpuPreference=2;'

# Installers, crash reporters, runtimes and other helpers that are not games
$SkipFilePattern = '^(unins.*|.*crash.*|.*redist.*|dxsetup|dxwebsetup|.*setup.*|.*install.*|.*updater.*|.*webhelper.*|.*reporter.*|dotnet.*|python.*|7z.*|zsync|zsyncmake|createdump|notification_helper|nwjc|elevate|chromedriver|ffmpeg|msgfmt|.*workshop.*upload.*|\._.*)\.exe$'
$SkipFolderPattern = '\\(_?CommonRedist|Redist|DirectX|vcredist|dotNetFx|__Installer|Installers?|__MACOSX)\\'
$WallpaperPattern = '\\wallpaper_engine(\\|$)'
$AntiCheatPattern = '^(EasyAntiCheat.*|BattlEye|AntiCheatExpert|GameGuard|XIGNCODE.*)$'

function Get-SteamLibraries {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { return }
    $libraries = @($steam.Replace('/', '\'))
    $index = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $index) {
        $text = Get-Content -LiteralPath $index -Raw -Encoding UTF8
        $libraries += [regex]::Matches($text, '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value.Replace('\\', '\') }
    }
    $libraries |
        ForEach-Object { $_.TrimEnd('\') } |
        Where-Object { Test-Path -LiteralPath "$_\steamapps" } |
        Sort-Object -Unique
}

function Get-ExtraFolders {
    Get-ListEntries $ExtraFoldersFile | Where-Object { Test-Path -LiteralPath $_ }
}

function Get-ScanFolders {
    $common = Get-SteamLibraries | ForEach-Object { "$_\steamapps\common" } | Where-Object { Test-Path -LiteralPath $_ }
    @($common) + @(Get-ExtraFolders) | Where-Object { $_ } | Sort-Object -Unique
}

function Get-GameFolders {
    Get-ExtraFolders
    foreach ($folder in Get-ScanFolders) {
        try { [IO.Directory]::GetDirectories($folder) } catch { Write-Log "Cannot read ${folder}: $($_.Exception.Message)" }
    }
}

# The game folder that a program belongs to, or nothing if it is not a game
function Get-GameFolder([string]$Path, [string[]]$ScanFolders) {
    foreach ($folder in $ScanFolders) {
        if (-not $Path.StartsWith("$folder\", [StringComparison]::OrdinalIgnoreCase)) { continue }
        $parts = $Path.Substring($folder.Length + 1).Split('\')
        if ($parts.Count -gt 1) { return Join-Path $folder $parts[0] }
        return $folder
    }
}

function Get-NearbyFolders([string]$GameFolder) {
    $GameFolder
    $level = @($GameFolder)
    foreach ($depth in 1..2) {
        $level = @(foreach ($folder in $level) {
            if ($folder -notlike '*_Data') { try { [IO.Directory]::GetDirectories($folder) } catch {} }
        })
        $level
    }
}

# Windows of games with anti-cheat are never touched.
function Test-AntiCheat([string]$GameFolder) {
    foreach ($folder in Get-NearbyFolders $GameFolder) {
        if ((Split-Path -Leaf $folder) -match $AntiCheatPattern -or
            [IO.File]::Exists("$folder\start_protected_game.exe") -or
            [IO.Directory]::Exists("$folder\Binaries\Win64\BattlEye") -or
            [IO.Directory]::Exists("$folder\Binaries\Win64\EasyAntiCheat")) { return $true }
    }
    return $false
}

function Find-GameExecutables([string[]]$Folders) {
    $excludes = @(Get-ListEntries $GpuExcludeFile)
    foreach ($folder in $Folders) {
        [WindowKitty.FileSearch]::Find($folder, '.exe') | Where-Object {
            $path = $_
            $name = [IO.Path]::GetFileName($path)
            $name -notmatch $SkipFilePattern -and
            $path -notmatch $SkipFolderPattern -and
            -not ($Settings.SkipWallpaperEngine -and $path -match $WallpaperPattern) -and
            -not ($path -match '\\jre\\bin\\' -and $name -notmatch '^javaw?\.exe$') -and
            -not (Test-PathMatch $path $excludes)
        }
    }
}

# Programs of installed games with a GPU preference. Windows keeps entries of removed games.
function Get-GpuPrograms([string]$Pattern = 'GpuPreference=\d') {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($GpuKeyPath)
    if (-not $key) { return }
    $folders = @(Get-ScanFolders)
    try {
        $key.GetValueNames() | Where-Object {
            [string]$key.GetValue($_) -match $Pattern -and [IO.File]::Exists($_) -and (Get-GameFolder $_ $folders)
        }
    } finally { $key.Close() }
}

function Get-HighPerformancePaths { Get-GpuPrograms $HighPerformanceValue }

function Backup-GpuPreference {
    $file = Join-Path $BackupDir ('backup_{0:yyyyMMdd_HHmmss}.reg' -f (Get-Date))
    $null = & reg.exe export "HKCU\$GpuKeyPath" $file /y
    Get-ChildItem -LiteralPath $BackupDir -Filter 'backup_*.reg' |
        Sort-Object Name -Descending |
        Select-Object -Skip ([Math]::Max(1, $Settings.BackupKeep)) |
        Remove-Item -Force
}

function Get-GpuPreference([string]$Path) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($GpuKeyPath)
    if ($key) { try { [string]$key.GetValue($Path) } finally { $key.Close() } }
}

function Get-GpuText([string]$Preference) {
    switch -Regex ($Preference) {
        'GpuPreference=2;' { $Strings.GpuHigh; return }
        'GpuPreference=1;' { $Strings.GpuLow; return }
        default            { $Strings.GpuAuto }
    }
}

# Returns the changed paths. Without -Force, programs that already have a GPU preference are left alone.
function Set-GpuPreference([string[]]$Paths, [switch]$Undo, [switch]$Force, [switch]$Preview) {
    $pattern = if ($Undo) { $HighPerformanceValue } elseif ($Force) { "^(?!.*$HighPerformanceValue)" } else { '^(?!.*GpuPreference=)' }
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($GpuKeyPath)
    try {
        $pending = @($Paths | Where-Object { $_ -and [string]$key.GetValue($_) -match $pattern } | Sort-Object -Unique)
        if ($pending.Count -and -not $Preview) {
            Backup-GpuPreference
            foreach ($path in $pending) {
                $new = [string]$key.GetValue($path) -replace 'GpuPreference=\d+;'
                if (-not $Undo) { $new = $HighPerformanceValue + $new }
                if ($new) { $key.SetValue($path, $new) } else { $key.DeleteValue($path) }
            }
        }
        $pending
    } finally { $key.Close() }
}

function Get-ManifestFolder([string]$Manifest) {
    try { $text = [IO.File]::ReadAllText($Manifest) } catch { return }
    $match = [regex]::Match($text, '"installdir"\s+"([^"]+)"')
    if (-not $match.Success) { return }
    $folder = Join-Path (Split-Path -Parent $Manifest) "common\$($match.Groups[1].Value)"
    if (Test-Path -LiteralPath $folder) { $folder }
}
