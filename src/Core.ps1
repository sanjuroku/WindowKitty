# Paths, settings, localized strings and logging.

$AppName = 'WindowKitty'
$AppVersion = '1.3.2'
$ProjectPage = 'https://github.com/sanjuroku/WindowKitty'
$AppId = 'WindowKitty'     # folder, registry key and lock
$InstallDir = Join-Path $env:LOCALAPPDATA $AppId
$IsInstalled = Test-Path -LiteralPath "$InstallDir\src\WindowKitty.ps1"
$DataDir = if ($IsInstalled) { $InstallDir } else { Join-Path $RootDir 'data' }   # portable unless installed
$MutexName = "Local\$AppId"

# Keeps error messages in the log English.
$SystemCulture = (Get-UICulture).Name
[Threading.Thread]::CurrentThread.CurrentUICulture = 'en-US'

$BackupDir = Join-Path $DataDir 'backups'
$LogFile = Join-Path $DataDir 'log.txt'
$SettingsFile = Join-Path $DataDir 'settings.json'
$GpuExcludeFile = Join-Path $DataDir 'exclude.txt'                # games that keep their GPU setting
$FullscreenFile = Join-Path $DataDir 'windowed-exclude.txt'       # games that stay fullscreen
$IgnoreFile = Join-Path $DataDir 'ignore.txt'                     # games whose windows are left alone
$OwnSettingsFile = Join-Path $DataDir 'own-settings.txt'          # games that keep their display setting in their saves
$ExtraFoldersFile = Join-Path $DataDir 'extra-folders.txt'
$WindowStateFile = Join-Path $DataDir 'windowed-state.json'       # original values, used to restore
$WindowSizeFile = Join-Path $DataDir 'window-size.json'

$IconPng = Join-Path $RootDir 'assets\icon.png'
$IconIco = Join-Path $RootDir 'assets\icon.ico'

$DefaultSettings = [ordered]@{
    Language            = 'auto'
    NotifyNewGames      = $true
    PollSeconds         = 30
    FullScanHours       = 3       # 0 = off
    SkipWallpaperEngine = $true
    BackupKeep          = 20
    HighGpuGames        = $true
    WindowedGames       = $true
    GameScreen          = 'External'   # 'External', 'Primary' or the id of a monitor
    ShowPanel           = $true
    TopKey              = 'Ctrl+Alt+T'
    CheckUpdates        = $true
}

# Modifiers (1 = Alt, 2 = Ctrl, 8 = Win) and virtual key code
$HotKeys = [ordered]@{
    'Ctrl+Alt+T' = 3, 0x54
    'Win+Ctrl+T' = 10, 0x54
    'F8'         = 0, 0x77
    'Off'        = 0, 0
}

$Languages = [ordered]@{
    'auto'  = $null
    'zh-CN' = '简体中文'
    'zh-TW' = '繁體中文'
    'ja-JP' = '日本語'
    'en-US' = 'English'
}

function Get-Settings {
    $values = [ordered]@{}
    $saved = $null
    if (Test-Path -LiteralPath $SettingsFile) {
        try { $saved = Get-Content -LiteralPath $SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json }
        catch { Write-Log "Settings could not be read, using defaults: $($_.Exception.Message)" }
    }
    foreach ($name in $DefaultSettings.Keys) {
        $values[$name] = if ($null -ne $saved.$name) { $saved.$name } else { $DefaultSettings[$name] }
    }
    if (-not $HotKeys.Contains([string]$values.TopKey)) { $values.TopKey = $DefaultSettings.TopKey }
    if (-not $Languages.Contains([string]$values.Language)) { $values.Language = 'auto' }
    if ($null -eq $saved.GameScreen -and $saved.PreferExternal -eq $false) { $values.GameScreen = 'Primary' }   # the checkbox of 1.1.0 and earlier
    [pscustomobject]$values
}

function Save-Settings($Value) {
    $script:Settings = $Value
    $Value | ConvertTo-Json | Set-Content -LiteralPath $SettingsFile -Encoding UTF8
}

function Get-LanguageCode([string]$Setting, [string]$Culture = $SystemCulture) {
    if ($Setting -ne 'auto') { return $Setting }
    switch -Regex ($Culture) {
        '^zh-(TW|HK|MO|Hant)' { return 'zh-TW' }
        '^zh'                 { return 'zh-CN' }
        '^ja'                 { return 'ja-JP' }
        default               { return 'en-US' }
    }
}

function Import-Strings {
    $script:LoadedLanguage = Get-LanguageCode $Settings.Language
    $script:Strings = Import-PowerShellDataFile -LiteralPath "$RootDir\locales\$LoadedLanguage.psd1"
}

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $LogFile -Encoding UTF8 -Value ('{0:yyyy-MM-dd HH:mm:ss}  {1}' -f (Get-Date), $Message)
}

# Event handlers must not throw, so their errors go to the log.
function Invoke-Logged([scriptblock]$Action, [string]$Context) {
    try { & $Action } catch { Write-Log "$Context failed: $($_.Exception.Message)" }
}

# Reads a text list: one entry per line, lines starting with # are comments.
function Get-ListEntries([string]$Path) {
    Read-ListFile $Path |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ -and -not $_.StartsWith('#') }
}

function Read-ListFile([string]$Path) {
    if (Test-Path -LiteralPath $Path) { Get-Content -LiteralPath $Path -Encoding UTF8 }
}

function Test-PathMatch([string]$Path, [string[]]$Entries) {
    foreach ($entry in $Entries) {
        if ($Path.IndexOf($entry, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
    }
    return $false
}

$null = New-Item -ItemType Directory -Path $DataDir, $BackupDir -Force
$Settings = Get-Settings
Import-Strings
