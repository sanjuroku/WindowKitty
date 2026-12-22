# Makes games start windowed by editing the settings that Unity and Unreal games save.
# Original values are kept in windowed-state.json so that they can be restored.

$UnityValues = @{
    Mode             = 'Screenmanager Fullscreen mode_h3630240806'      # 1 = borderless, 3 = windowed
    LegacyFullscreen = 'Screenmanager Is Fullscreen mode_h3981298716'   # older Unity versions, 0 = windowed
    UseNative        = 'Screenmanager Resolution Use Native_h1405027254'
    Width            = 'Screenmanager Resolution Width_h182942802'
    Height           = 'Screenmanager Resolution Height_h2627697771'
    WindowWidth      = 'Screenmanager Resolution Window Width_h2524650974'
    WindowHeight     = 'Screenmanager Resolution Window Height_h1684712807'
    OwnWidth         = 'width_h191264035'                               # extra copy kept by some games
    OwnHeight        = 'height_h1581003770'
}
$UnrealPlatforms = 'Windows', 'WindowsNoEditor', 'WindowsClient'
$DesktopToyPattern = '\\(BongoCat|MaboroshiCaravan)(\\|$)'
$InternalConnections = 6, 11, 13, 2147483648   # LVDS, embedded DisplayPort, embedded UDI, internal

# ---- Screens ----

# The monitor of each screen, by device name: whether it is built in, and the name the monitor reports
function Get-ScreenMonitors {
    $names = @{}
    Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction SilentlyContinue |
        ForEach-Object { $names[$_.InstanceName] = -join ($_.UserFriendlyName | Where-Object { $_ } | ForEach-Object { [char]$_ }) }
    $connections = @(Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorConnectionParams | Where-Object Active)
    $monitors = @{}
    foreach ($screen in [System.Windows.Forms.Screen]::AllScreens) {
        $id = $WindowApi::GetMonitorId($screen.DeviceName)
        $connection = $connections | Where-Object { $id.IndexOf(($_.InstanceName -replace '_\d+$').Replace('\', '#') + '#', [StringComparison]::OrdinalIgnoreCase) -ge 0 } | Select-Object -First 1
        if ($connection) {
            $monitors[$screen.DeviceName] = [pscustomobject]@{ Internal = [uint32]$connection.VideoOutputTechnology -in $InternalConnections; Name = $names[$connection.InstanceName] }
        }
    }
    $monitors
}

# The external monitor, preferring the primary one, then the largest
function Get-ExternalScreen {
    try {
        $monitors = Get-ScreenMonitors
        [System.Windows.Forms.Screen]::AllScreens | Where-Object { $monitors[$_.DeviceName] -and -not $monitors[$_.DeviceName].Internal } |
            Sort-Object { -not $_.Primary }, { -$_.Bounds.Width * $_.Bounds.Height } | Select-Object -First 1
    } catch { Write-Log "External monitor detection failed: $($_.Exception.Message)" }
}

# E.g. "DELL U2720Q · 2560×1440 · right"; the side, seen from screen From, is only given with From
function Get-ScreenDescription($Screen, $Monitors, $From) {
    $monitor = $Monitors[$Screen.DeviceName]
    $name = if ($monitor.Internal) { $Strings.BuiltInScreen } else { $monitor.Name }
    $size = "$($Screen.Bounds.Width)$([char]0xD7)$($Screen.Bounds.Height)"
    if (-not $From) { return (@($name, $size) | Where-Object { $_ }) -join " $([char]0xB7) " }
    $dx = $Screen.Bounds.X + $Screen.Bounds.Width / 2 - $From.Bounds.X - $From.Bounds.Width / 2
    $dy = $Screen.Bounds.Y + $Screen.Bounds.Height / 2 - $From.Bounds.Y - $From.Bounds.Height / 2
    $side = if ([Math]::Abs($dx) -ge [Math]::Abs($dy)) { if ($dx -lt 0) { $Strings.ScreenLeft } else { $Strings.ScreenRight } }
            elseif ($dy -lt 0) { $Strings.ScreenAbove } else { $Strings.ScreenBelow }
    (@($name, $size, $side) | Where-Object { $_ }) -join " $([char]0xB7) "
}

# The screen chosen in the settings; a chosen monitor that is not connected counts as 'External'
function Get-TargetScreen {
    if ($Settings.GameScreen -eq 'Primary') { return [System.Windows.Forms.Screen]::PrimaryScreen }
    $screen = [System.Windows.Forms.Screen]::AllScreens | Where-Object { $WindowApi::GetMonitorId($_.DeviceName) -eq $Settings.GameScreen } | Select-Object -First 1
    if (-not $screen) { $screen = Get-ExternalScreen }
    if ($screen) { $screen } else { [System.Windows.Forms.Screen]::PrimaryScreen }
}

function Get-DefaultSize([System.Windows.Forms.Screen]$Screen) {
    $size = $WindowApi::GetDesktopSize($Screen)
    [pscustomobject]@{ W = [int][Math]::Floor($size.Width / 3) * 2; H = [int][Math]::Floor($size.Height / 3) * 2 }
}

# ---- Stored data ----

function Read-JsonList([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $items = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
        $items | Where-Object { $_ }
    }
}

# Writes to a temporary file first, so that a crash cannot destroy the original values.
function Save-JsonList([string]$Path, $Items) {
    ConvertTo-Json -InputObject @($Items) | Set-Content -LiteralPath "$Path.tmp" -Encoding UTF8
    Move-Item -LiteralPath "$Path.tmp" -Destination $Path -Force
}

function Get-WindowState {
    $state = @{}
    foreach ($entry in Read-JsonList $WindowStateFile) { $state["$($entry.Path)|$($entry.Name)"] = $entry }
    $state
}

function Get-ChosenSize([string]$GameFolder) {
    if ($null -eq $script:ChosenSizes) {
        $script:ChosenSizes = @{}
        foreach ($entry in Read-JsonList $WindowSizeFile) { $ChosenSizes[$entry.Dir] = $entry }
    }
    $ChosenSizes[$GameFolder]
}

function Set-ChosenSize([string]$GameFolder, [int]$Width, [int]$Height) {
    $null = Get-ChosenSize $GameFolder
    $ChosenSizes[$GameFolder] = [pscustomobject]@{ Dir = $GameFolder; W = $Width; H = $Height }
    Save-JsonList $WindowSizeFile $ChosenSizes.Values
}

function Clear-ChosenSize([string]$GameFolder) {
    $null = Get-ChosenSize $GameFolder
    $ChosenSizes.Remove($GameFolder)
    Save-JsonList $WindowSizeFile $ChosenSizes.Values
}

function Read-TextFile([string]$Path) {
    $reader = New-Object IO.StreamReader($Path, (New-Object Text.UTF8Encoding($false)), $true)
    try { [pscustomobject]@{ Text = $reader.ReadToEnd(); Encoding = $reader.CurrentEncoding } } finally { $reader.Dispose() }
}

# ---- Game checks ----

function Test-KeepFullscreen([string]$Path, [string[]]$Entries) {
    $Path -match $WallpaperPattern -or (Test-PathMatch $Path $Entries)
}

# Like games with anti-cheat, their windows are never touched.
function Test-UserIgnored([string]$GameFolder) {
    Test-PathMatch "$GameFolder\" @(Get-ListEntries $IgnoreFile)
}

# Desktop pets and very wide or tall windows keep their size.
function Test-DesktopToy([string]$GameFolder, $Width, $Height) {
    $GameFolder -match $DesktopToyPattern -or
        [bool]($Width -and $Height -and ($Width -lt $Height -or $Width / $Height -gt 2.5))
}

function Get-RunningPaths {
    Get-Process | ForEach-Object { try { $_.Path } catch {} } | Where-Object { $_ } | Sort-Object -Unique
}

function Test-GameRunning([string]$GameFolder, [string[]]$RunningPaths) {
    foreach ($path in $RunningPaths) {
        if ($path.StartsWith("$GameFolder\", [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

# ---- Unity ----

# Unity writes a name as its length, the UTF-8 bytes and padding to a multiple of four.
function ConvertTo-UnityString([string]$Text, [Text.Encoding]$Latin) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
    $Latin.GetString([BitConverter]::GetBytes($bytes.Length)) + $Latin.GetString($bytes) + ("`0" * ((4 - $bytes.Length % 4) % 4))
}

# All "company\product" registry keys with Unity settings, with the form used in game files
function Get-UnityProducts([Text.Encoding]$Latin) {
    $products = @{}
    $software = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software')
    foreach ($company in $software.GetSubKeyNames()) {
        if ($company -in 'Microsoft', 'Classes', 'Policies', 'Wow6432Node') { continue }
        try {
            $companyKey = $software.OpenSubKey($company)
            foreach ($product in $companyKey.GetSubKeyNames()) {
                $productKey = $companyKey.OpenSubKey($product)
                if (@($productKey.GetValueNames() -like 'Screenmanager *').Count) {
                    $products["Software\$company\$product"] = (ConvertTo-UnityString $company $Latin) + (ConvertTo-UnityString $product $Latin)
                }
            }
        } catch {}   # keys without read access are not games
    }
    $products
}

# The registry key of a Unity game. Old games have no app.info, so the names found
# in the registry are searched in the game data; that works after the first start.
function Get-UnityKeyPath([string]$DataFolder) {
    if ([IO.File]::Exists("$DataFolder\app.info")) {
        $company, $product = [IO.File]::ReadAllLines("$DataFolder\app.info")
        if ($company -and $product -and -not "$company$product".Contains('\')) { return "Software\$company\$product" }
        return
    }
    $file = "$DataFolder\globalgamemanagers", "$DataFolder\mainData" | Where-Object { [IO.File]::Exists($_) } | Select-Object -First 1
    if (-not $file) { return }
    $latin = [Text.Encoding]::GetEncoding(28591)
    if ($null -eq $script:UnityProducts) { $script:UnityProducts = Get-UnityProducts $latin }
    $stream = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')
    try {
        $buffer = New-Object byte[] ([int][Math]::Min($stream.Length, 4MB))
        $text = $latin.GetString($buffer, 0, $stream.Read($buffer, 0, $buffer.Length))
    } finally { $stream.Dispose() }
    foreach ($path in $UnityProducts.Keys) {
        if ($text.IndexOf($UnityProducts[$path], [StringComparison]::Ordinal) -ge 0) { return $path }
    }
}

function Read-UnitySettings([string]$KeyPath) {
    $values = @{}
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($KeyPath)
    if ($key) {
        try { foreach ($name in $UnityValues.Keys) { $values[$name] = $key.GetValue($UnityValues[$name]) } } finally { $key.Close() }
    }
    $values
}

function Test-UnityWindowed([hashtable]$Values) {
    if ($null -ne $Values.Mode) { $Values.Mode -eq 3 } else { $Values.LegacyFullscreen -eq 0 }
}

# A larger size set earlier is kept, so that unplugging the monitor changes nothing.
function Get-AutoSize($DefaultSize, $WidthEntry, $HeightEntry) {
    if ($WidthEntry -and $HeightEntry -and [int]$WidthEntry.New -gt $DefaultSize.W) {
        return [pscustomobject]@{ W = [int]$WidthEntry.New; H = [int]$HeightEntry.New }
    }
    $DefaultSize
}

function Get-UnityChanges([string]$GameFolder, [string]$KeyPath, $DefaultSize, [hashtable]$State) {
    $current = Read-UnitySettings $KeyPath
    $windowed = Test-UnityWindowed $current
    if ($windowed -and (Test-DesktopToy $GameFolder $current.Width $current.Height)) { return }

    $ownSize = $current.OwnWidth -ge 200 -and $current.OwnHeight -ge 150 -and
        $current.OwnWidth -eq $current.Width -and $current.OwnHeight -eq $current.Height
    $size = Get-ChosenSize $GameFolder
    if (-not $size) {
        $widthEntry = $State["$KeyPath|$($UnityValues.Width)"]
        $heightEntry = $State["$KeyPath|$($UnityValues.Height)"]
        $size = Get-AutoSize $DefaultSize $widthEntry $heightEntry

        # Games made for 4:3 or 5:4, or with their own size setting, keep their aspect ratio.
        $baseWidth = if (-not $ownSize -and $widthEntry.Old) { [int]$widthEntry.Old } else { $current.Width }
        $baseHeight = if (-not $ownSize -and $heightEntry.Old) { [int]$heightEntry.Old } else { $current.Height }
        if ($baseWidth -and $baseHeight) {
            $ratio = $baseWidth / $baseHeight
            if ($ownSize -or [Math]::Abs($ratio - 4 / 3) -lt 0.005 -or [Math]::Abs($ratio - 5 / 4) -lt 0.005) {
                $scale = [Math]::Min([double]($size.W / $baseWidth), [double]($size.H / $baseHeight))
                $size = [pscustomobject]@{
                    W = [int][Math]::Round($baseWidth * $scale / 2) * 2
                    H = [int][Math]::Round($baseHeight * $scale / 2) * 2
                }
            }
        }
    }

    $resize = $current.Width -ne $size.W -or $current.Height -ne $size.H
    if ($windowed -and -not $resize) { return }
    $wanted = [ordered]@{ UseNative = 0 }
    if ($null -ne $current.Mode -or $null -eq $current.LegacyFullscreen) { $wanted.Mode = 3 }
    if ($null -ne $current.LegacyFullscreen -or $null -eq $current.Mode) { $wanted.LegacyFullscreen = 0 }
    if ($resize) {
        $wanted.Width = $size.W
        $wanted.Height = $size.H
        if ($ownSize) { $wanted.OwnWidth = $size.W; $wanted.OwnHeight = $size.H }
        if ($null -ne $current.WindowWidth -and $null -ne $current.WindowHeight) { $wanted.WindowWidth = $size.W; $wanted.WindowHeight = $size.H }
    }
    foreach ($name in $wanted.Keys) {
        if ($null -eq $current[$name] -or $current[$name] -ne $wanted[$name]) {
            [pscustomobject]@{ Kind = 'reg'; Dir = $GameFolder; Path = $KeyPath; Name = $UnityValues[$name]; Old = $current[$name]; New = $wanted[$name] }
        }
    }
}

# ---- Unreal ----

# Saved under the project name, or by some games under the game folder name
function Get-UnrealConfigs([string]$ProjectFolder, [string]$GameFolder) {
    if (-not [IO.Directory]::Exists("$ProjectFolder\Content\Paks")) { return }
    foreach ($name in (Split-Path -Leaf $ProjectFolder), (Split-Path -Leaf $GameFolder) | Select-Object -Unique) {
        $saved = Join-Path $env:LOCALAPPDATA "$name\Saved\Config"
        $UnrealPlatforms | ForEach-Object { "$saved\$_\GameUserSettings.ini" } | Where-Object { [IO.File]::Exists($_) }
    }
}

function Read-UnrealSettings([string]$IniFile) {
    $text = (Read-TextFile $IniFile).Text
    $values = @{}
    foreach ($match in [regex]::Matches($text, '(?m)^(FullscreenMode|LastConfirmedFullscreenMode|PreferredFullscreenMode|ResolutionSize[XY]|LastUserConfirmedResolutionSize[XY])=(\d+)')) {
        $values[$match.Groups[1].Value] = [int]$match.Groups[2].Value
    }
    if ($values.ContainsKey('FullscreenMode')) { $values }
}

function Get-UnrealChanges([string]$GameFolder, [string]$IniFile, $DefaultSize, [hashtable]$State) {
    $current = Read-UnrealSettings $IniFile
    if (-not $current) { return }
    $size = Get-ChosenSize $GameFolder
    if (-not $size) { $size = Get-AutoSize $DefaultSize $State["$IniFile|ResolutionSizeX"] $State["$IniFile|ResolutionSizeY"] }
    $hasSize = $current.ContainsKey('ResolutionSizeX') -and $current.ContainsKey('ResolutionSizeY')
    $resize = $hasSize -and ($current.ResolutionSizeX -ne $size.W -or $current.ResolutionSizeY -ne $size.H)
    if ($current.FullscreenMode -eq 2 -and -not $resize) { return }
    foreach ($name in $current.Keys) {
        $value = if ($name -like '*FullscreenMode') { 2 } elseif (-not $resize) { continue } elseif ($name -like '*X') { $size.W } else { $size.H }
        if ($current[$name] -ne $value) {
            [pscustomobject]@{ Kind = 'ini'; Dir = $GameFolder; Path = $IniFile; Name = $name; Old = "$($current[$name])"; New = "$value" }
        }
    }
}

# ---- Apply and restore ----

# The values a game needs to start windowed. Changes nothing.
function Get-WindowChanges([string]$GameFolder, $DefaultSize, [hashtable]$State = @{}) {
    foreach ($folder in Get-NearbyFolders $GameFolder) {
        if ($folder -like '*_Data') {
            $keyPath = Get-UnityKeyPath $folder
            if ($keyPath) { Get-UnityChanges $GameFolder $keyPath $DefaultSize $State }
        } else {
            foreach ($file in Get-UnrealConfigs $folder $GameFolder) { Get-UnrealChanges $GameFolder $file $DefaultSize $State }
        }
    }
}

# With $State, the values from before the tool changed them
function Get-SavedWindow([string]$GameFolder, [hashtable]$State = @{}) {
    foreach ($folder in Get-NearbyFolders $GameFolder) {
        if ($folder -like '*_Data') {
            $keyPath = Get-UnityKeyPath $folder
            if (-not $keyPath) { continue }
            $values = Read-UnitySettings $keyPath
            foreach ($name in $UnityValues.Keys) {
                $entry = $State["$keyPath|$($UnityValues[$name])"]
                if ($entry) { $values[$name] = $entry.Old }
            }
            if ($null -ne $values.Width) {
                return [pscustomobject]@{ W = $values.Width; H = $values.Height; Windowed = Test-UnityWindowed $values }
            }
        } else {
            foreach ($file in Get-UnrealConfigs $folder $GameFolder) {
                $values = Read-UnrealSettings $file
                foreach ($name in @($values.Keys)) {
                    $entry = $State["$file|$name"]
                    if ($entry) { $values[$name] = [int]$entry.Old }
                }
                if ($values.ResolutionSizeX -and $values.ResolutionSizeY) {
                    return [pscustomobject]@{ W = $values.ResolutionSizeX; H = $values.ResolutionSizeY; Windowed = $values.FullscreenMode -eq 2 }
                }
            }
        }
    }
}

# With -OnlyIf, a value that was changed by someone else in the meantime is left alone.
function Write-WindowValue($Entry, $Value, $OnlyIf) {
    if ($Entry.Kind -eq 'reg') {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Entry.Path)
        try {
            if ($null -ne $OnlyIf -and $key.GetValue($Entry.Name) -ne $OnlyIf) { return }
            if ($null -eq $Value) { $key.DeleteValue($Entry.Name, $false) }
            else { $key.SetValue($Entry.Name, [int]$Value, [Microsoft.Win32.RegistryValueKind]::DWord) }
        } finally { $key.Close() }
    } elseif ([IO.File]::Exists($Entry.Path)) {
        $file = Read-TextFile $Entry.Path
        $old = if ($null -ne $OnlyIf) { [regex]::Escape("$OnlyIf") } else { '\d+' }
        $text = [regex]::Replace($file.Text, "(?m)^$($Entry.Name)=$old(?=\r?$)", "$($Entry.Name)=$Value")
        if ($text -cne $file.Text) { [IO.File]::WriteAllText($Entry.Path, $text, $file.Encoding) }
    }
}

# Games whose settings files are not changed
function Get-KeepOwnEntries { @(Get-ListEntries $FullscreenFile) + @(Get-ListEntries $IgnoreFile) + @(Get-ListEntries $OwnSettingsFile) }

# Makes games start windowed. Returns the names of the changed games.
function Set-WindowedConfig([string[]]$GameFolders) {
    $size = Get-DefaultSize (Get-TargetScreen)
    $keepOwn = Get-KeepOwnEntries
    $running = @(Get-RunningPaths)
    $state = Get-WindowState
    $script:UnityProducts = $null   # games started for the first time have new registry keys
    $changes = @(foreach ($folder in $GameFolders) {
        if ((Test-KeepFullscreen "$folder\" $keepOwn) -or (Test-GameRunning $folder $running) -or (Test-AntiCheat $folder)) { continue }
        try { Get-WindowChanges $folder $size $state } catch { Write-Log "Cannot read the window settings of ${folder}: $($_.Exception.Message)" }
    })
    if (-not $changes.Count) { return }

    foreach ($change in $changes) {
        $id = "$($change.Path)|$($change.Name)"
        if ($state.ContainsKey($id)) { $state[$id].New = $change.New } else { $state[$id] = $change }
    }
    Save-JsonList $WindowStateFile $state.Values
    $changes | ForEach-Object {
        $change = $_
        try { Write-WindowValue $change $change.New; Split-Path -Leaf $change.Dir }
        catch { Write-Log "Cannot change $($change.Path): $($_.Exception.Message)" }
    } | Sort-Object -Unique
}

# Restores all games, or only those that must not be changed any more. Running games are
# skipped and restored later.
function Restore-WindowedConfig([switch]$All) {
    $state = Get-WindowState
    if (-not $state.Count) { return }
    $keepOwn = Get-KeepOwnEntries
    $running = @(Get-RunningPaths)
    $restored = @($state.Values | Group-Object Dir | ForEach-Object {
        $folder = $_.Name
        if (-not $All -and -not (Test-KeepFullscreen "$folder\" $keepOwn) -and -not (Test-AntiCheat $folder)) { return }
        if (Test-GameRunning $folder $running) { return }
        foreach ($entry in $_.Group) {
            try { Write-WindowValue $entry $entry.Old $entry.New; $state.Remove("$($entry.Path)|$($entry.Name)") }
            catch { Write-Log "Cannot restore $($entry.Path): $($_.Exception.Message)" }
        }
        Split-Path -Leaf $folder
    })
    if (-not $restored.Count) { return }
    Save-JsonList $WindowStateFile $state.Values
    Write-Log "Restored the original window settings: $($restored -join '; ')"
}

# How a game is handled. The result is a key, shown as $Strings.Mode<key>.
function Get-WindowMode([string]$GameFolder, [string[]]$KeepFullscreen) {
    if ($GameFolder -match $WallpaperPattern) { return 'Wallpaper' }
    if (Test-UserIgnored $GameFolder) { return 'Ignored' }
    if (Test-PathMatch "$GameFolder\" $KeepFullscreen) { return 'Fullscreen' }
    if (Test-AntiCheat $GameFolder) { return 'AntiCheat' }
    if (-not $Settings.WindowedGames) { return 'Disabled' }
    if (Test-PathMatch "$GameFolder\" @(Get-ListEntries $OwnSettingsFile)) { return 'AtStartup' }
    $mode = 'AtStartup'
    foreach ($folder in Get-NearbyFolders $GameFolder) {
        $windowed = if ($folder -like '*_Data') {
            $keyPath = Get-UnityKeyPath $folder
            if ($keyPath) { Test-UnityWindowed (Read-UnitySettings $keyPath) }
        } else {
            foreach ($file in Get-UnrealConfigs $folder $GameFolder) {
                $values = Read-UnrealSettings $file
                -not $values -or $values.FullscreenMode -eq 2
            }
        }
        if ($windowed -contains $false) { return 'Pending' }
        if ($windowed) { $mode = 'Windowed' }
    }
    $mode
}
