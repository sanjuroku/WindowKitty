# The tray tool: watches for new games and adjusts game windows when they start.

$ToastAppId = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
$StartupSeconds = 90    # a game window is only adjusted during this time after its start
$SettleSeconds = 8      # a window that stays this long counts as started
$SizeRetrySeconds = 2   # between two attempts to set the size chosen by the user
$SizeAttempts = 5
$RpgMakerWindowPattern = '^RGSS Player$'
$ManifestSeconds = 30   # a Steam manifest must be unchanged this long, so downloads are finished

$TrackedGames = @{}
$CurrentGameId = 0
$ManifestTimes = $null
$WatchedFolders = $null
$PendingManifests = @{}

# ---- Notifications and scans ----

function Show-Notification([string]$Title, [string]$Text) {
    try {
        $null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
        $escaped = $Title, $Text, ([Uri]$IconPng).AbsoluteUri | ForEach-Object { [Security.SecurityElement]::Escape($_) }
        $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
        $xml.LoadXml(("<toast><visual><binding template='ToastGeneric'><text>{0}</text><text>{1}</text>" +
            "<image placement='appLogoOverride' src='{2}'/></binding></visual></toast>") -f $escaped)
        $toast = New-Object Windows.UI.Notifications.ToastNotification($xml)
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($ToastAppId).Show($toast)
    } catch {
        Write-Log "Toast failed, using a balloon tip: $($_.Exception.Message)"
        $Tray.ShowBalloonTip(8000, $Title, $Text, 'Info')
    }
}

function Update-TrayStatus {
    $folders = @(Get-ScanFolders)
    $count = @(Get-HighPerformancePaths | ForEach-Object { Get-GameFolder $_ $folders } | Sort-Object -Unique).Count
    $StatusItem.Text = $Strings.StatusCount -f $count
}

# Scans the given games, or all games.
# Returns the number of programs whose GPU setting changed.
function Invoke-Scan([string]$Reason, [string[]]$GameFolders) {
    $changed = @()
    try {
        $scanFolders = @(Get-ScanFolders)
        $searchFolders = if ($GameFolders) { $GameFolders } else { $scanFolders }
        if ($Settings.HighGpuGames) { $changed = @(Set-GpuPreference (Find-GameExecutables $searchFolders)) }   # when off, games set earlier stay as they are
        if ($changed.Count) {
            Write-Log "$Reason, high-performance GPU: $(($changed | Split-Path -Leaf) -join '; ')"
            $names = @($changed | ForEach-Object { Split-Path -Leaf (Get-GameFolder $_ $scanFolders) } | Sort-Object -Unique)
            if ($Settings.NotifyNewGames) { Show-Notification $Strings.GpuChanged (Join-Names $names) }
        }
    } catch { Write-Log "Setting the GPU failed: $($_.Exception.Message)" }
    Invoke-WindowedScan $Reason $(if ($GameFolders) { $GameFolders } else { Get-GameFolders }) -Notify
    Update-TrayStatus
    $changed.Count
}

function Invoke-WindowedScan([string]$Reason, [string[]]$GameFolders, [switch]$Notify) {
    Invoke-Logged {
        Restore-WindowedConfig -All:(-not $Settings.WindowedGames)
        if (-not $Settings.WindowedGames) { return }
        $names = @(Set-WindowedConfig $GameFolders)
        if (-not $names.Count) { return }
        Write-Log "$Reason, windowed mode: $($names -join '; ')"
        if ($Notify -and $Settings.NotifyNewGames) { Show-Notification $Strings.WindowedChanged (Join-Names $names) }
    } 'Setting windowed mode'
}

function Find-ChangedManifests {
    $now = Get-Date
    $first = $null -eq $ManifestTimes
    if ($first) { $script:ManifestTimes = @{} }
    foreach ($library in Get-SteamLibraries) {
        foreach ($file in Get-ChildItem -LiteralPath "$library\steamapps" -Filter 'appmanifest_*.acf' -File -ErrorAction SilentlyContinue) {
            if (-not $first -and $ManifestTimes[$file.FullName] -ne $file.LastWriteTimeUtc) { $PendingManifests[$file.FullName] = $now }
            $ManifestTimes[$file.FullName] = $file.LastWriteTimeUtc
        }
    }
    foreach ($path in @($PendingManifests.Keys)) {
        if (($now - $PendingManifests[$path]).TotalSeconds -ge $ManifestSeconds) {
            $PendingManifests.Remove($path)
            $path
        }
    }
}

function Invoke-Poll {
    $script:WatchedFolders = $null   # read again, libraries may have been added
    $folders = @(Find-ChangedManifests | ForEach-Object { Get-ManifestFolder $_ } | Sort-Object -Unique)
    if ($folders.Count) { $null = Invoke-Scan 'New game' $folders }
    if ($Settings.FullScanHours -gt 0 -and ((Get-Date) - $LastFullScan).TotalHours -ge $Settings.FullScanHours) {
        $script:LastFullScan = Get-Date
        $null = Invoke-Scan 'Regular scan'
    }
}

# ---- Game windows ----

# Engines that switch to a window with Alt+Enter: Unity, Ren'Py, GameMaker, Unreal, RPG Maker
function Test-AltEnterEngine($Game) {
    $folder = Split-Path -Parent $Game.Path
    $markers = "$folder\UnityPlayer.dll", ($Game.Path -replace '\.exe$', '_Data'), "$folder\data.win", "$folder\RGSS*", "$($Game.Folder)\renpy", "$($Game.Folder)\Engine\Binaries"
    foreach ($marker in $markers) {
        $parent, $leaf = (Split-Path -Parent $marker), (Split-Path -Leaf $marker)
        if ([IO.Directory]::Exists($parent) -and @([IO.Directory]::EnumerateFileSystemEntries($parent, $leaf)).Count) { return $true }
    }
    return $false
}

# RPG Maker XP always draws 640x480 in the top left corner, a larger window only gets black borders.
# Later versions stretch the picture. Replacements such as mkxp use another window class.
function Test-FixedPicture($Game) {
    $ini = [IO.Path]::ChangeExtension($Game.Path, '.ini')
    $WindowApi::GetClass($Game.Window) -match $RpgMakerWindowPattern -and [IO.File]::Exists($ini) -and
        [IO.File]::ReadAllText($ini) -match '(?mi)^\s*Library\s*=.*RGSS10'
}

# The state of a newly seen process, or nothing if it is not a game
function New-TrackedGame([int]$ProcessId) {
    $path = $WindowApi::GetProcessPath($ProcessId)
    if (-not $WatchedFolders) { $script:WatchedFolders = @(Get-ScanFolders) }
    $folder = if ($path) { Get-GameFolder $path $WatchedFolders }
    if (-not $folder) { return }
    $now = Get-Date
    $started = try { (Get-Process -Id $ProcessId).StartTime } catch { $now }
    $game = @{
        Folder       = $folder
        Path         = $path
        Started      = $started
        Deadline     = $started.AddSeconds($StartupSeconds)
        Ignored      = $path -match $WallpaperPattern -or (Test-DesktopToy $folder) -or (Split-Path -Leaf $path) -match $SkipFilePattern
        AntiCheat    = Test-AntiCheat $folder
        UserIgnored  = Test-UserIgnored $folder
        Window       = $null
        FixedPicture = $false    # a new window size would not change the picture
        Screen       = $null
        Placed       = @{}
        Original     = @{}       # per window: its size before the tool changed it
        Sightings    = 0
        Attempt      = 0         # 1 = Alt+Enter sent, 2 = window style changed
        NextStep     = $now
        Windowed     = $false    # nothing left to do about fullscreen
        Fit          = $false    # the window size still has to be adjusted
        SizeCheck    = $null
        Sized        = $true     # nothing left to do about the size chosen by the user
        SizeWindow   = $null
        SizeSince    = $now
        SizeTries    = 0
        SizeBefore   = $null
        NextSize     = $now
        StableFrom   = $now
        StableWindow = $null
        Reported     = $false    # the window after the startup time is logged
    }
    if ($game.Ignored -or $game.AntiCheat -or $game.UserIgnored) { $game.Deadline = [DateTime]::MinValue }
    if ($game.AntiCheat) { Write-Log "Game with anti-cheat, window left alone: $path" }
    if ($now -lt $game.Deadline) {
        $game.Windowed = -not $Settings.WindowedGames -or (Test-KeepFullscreen $path (Get-ListEntries $FullscreenFile))
        $game.Sized = $game.Windowed
        $game.Screen = Get-TargetScreen
    }
    $game
}

function Remove-ClosedGames {
    foreach ($id in @($TrackedGames.Keys)) {
        if (Get-Process -Id $id -ErrorAction SilentlyContinue) { continue }
        $folder = $TrackedGames[$id].Folder
        $TrackedGames.Remove($id)
        if ($id -eq $CurrentGameId -and $script:Panel -and $Panel.Auto) { Close-GamePanel }
        Invoke-WindowedScan 'Game closed' $folder   # the game may have saved its own settings again
    }
}

# Runs every second.
function Invoke-WindowTick {
    Remove-ClosedGames
    foreach ($game in @($TrackedGames.Values)) { Read-OriginalSize $game; Update-ChosenSize $game }
    $window = $WindowApi::GetForegroundWindow()
    if ($window -eq [IntPtr]::Zero) { return }
    $id = [int]$WindowApi::GetProcessId($window)
    if (-not $TrackedGames.ContainsKey($id)) {
        $game = New-TrackedGame $id
        if (-not $game) { return }
        $TrackedGames[$id] = $game
    }
    $game = $TrackedGames[$id]
    $isMain = $WindowApi::IsMainWindow($window)
    if ($isMain -and -not $game.Ignored) {
        $isNew = -not $game.Window -and (Get-Date) -lt $game.Started.AddSeconds($StartupSeconds)
        if (-not $game.Window) { Write-Log "Game started, $(Get-WindowDescription $window): $($game.Path)" }
        if ($game.Window -ne $window) {
            $game.Window = $window
            $game.FixedPicture = Test-FixedPicture $game
        }
        if (-not $game.Original[$window]) {
            # When the tool starts later than the game, the size may already be changed.
            $until = if ((Get-Date) -lt $game.Started.AddSeconds($StartupSeconds)) { (Get-Date).AddSeconds($SettleSeconds) } else { [DateTime]::MinValue }
            $game.Original[$window] = @{ Size = $null; Until = $until }
            Read-OriginalSize $game
        }
        $script:CurrentGameId = $id
        $leftAlone = $game.AntiCheat -or $game.UserIgnored   # the menu still opens the panel
        if ($isNew -and $Settings.ShowPanel -and -not $leftAlone) { Invoke-Logged { Show-GamePanel -Auto } 'Opening the panel' }
    }
    if ($game.Window -and -not $game.Reported -and (Get-Date) -gt $game.Started.AddSeconds($StartupSeconds)) {
        $game.Reported = $true
        Write-Log "After the startup time, $(Get-WindowDescription $game.Window): $($game.Path)"
    }
    if ((Get-Date) -gt $game.Deadline -or (Get-Date) -lt $game.NextStep) { return }
    Confirm-GameSize $game
    $game.Sightings = if ($isMain) { $game.Sightings + 1 } else { 0 }
    if ($game.Sightings -ge 2) { Update-GameWindow $game $window }   # ignores splash screens
}

# Games may change their size while loading, so it is read until the window has settled.
function Read-OriginalSize($Game) {
    $window = $Game.Window
    if (-not $window) { return }
    $original = $Game.Original[$window]
    if (-not $original -or (Get-Date) -gt $original.Until -or $WindowApi::IsMinimized($window) -or $WindowApi::IsFullscreen($window)) { return }
    $size = $WindowApi::GetClientSize($window)
    if (-not $size.IsEmpty) { $original.Size = $size }
}

# Called before the tool changes the window
function Complete-OriginalSize($Game, [IntPtr]$Window) {
    $original = $Game.Original[$Window]
    if ($original) { $original.Until = [DateTime]::MinValue }
}

# The window size of the game itself, or nothing if it is unknown or the game starts fullscreen
function Get-OriginalSize($Game) {
    $state = Get-WindowState
    if (@($state.Values | Where-Object Dir -eq $Game.Folder).Count) {
        $saved = Get-SavedWindow $Game.Folder $state
        if ($saved.Windowed) { return New-Object System.Drawing.Size($saved.W, $saved.H) }
    } else { $Game.Original[$Game.Window].Size }
}

# Every step happens once per start,
# so later changes by the user are never undone.
function Update-GameWindow($Game, [IntPtr]$Window) {
    $fullscreen = $WindowApi::IsFullscreen($Window)
    if (-not $Game.Windowed -and -not $fullscreen) {
        if ($Game.StableWindow -ne $Window) { $Game.StableWindow = $Window; $Game.StableFrom = Get-Date }
        if ($Game.Attempt -gt 0) {
            Write-Log "Switched to a window: $($Game.Path)"
            $Game.Sized = $false
            $Game.SizeWindow = $null   # the chosen size is set again
        }
        if ($Game.Attempt -gt 0 -or ((Get-Date) - $Game.StableFrom).TotalSeconds -ge $SettleSeconds) { $Game.Windowed = $Game.Fit = $true }
    }
    if ($Game.Windowed -or -not $fullscreen) {
        if ($Game.Screen -and -not $Game.Placed[$Window]) {
            $Game.Placed[$Window] = $true
            Move-GameToExternalScreen $Game $Window
        } elseif ($Game.Fit -and -not $fullscreen) {
            $Game.Fit = $false
            Set-GameStartSize $Game $Window
        }
        return
    }
    $Game.NextStep = (Get-Date).AddSeconds(3)
    Complete-OriginalSize $Game $Window
    if ($Game.Attempt -eq 0 -and (Test-AltEnterEngine $Game)) {
        $Game.Attempt = 1
        if ($WindowApi::GetForegroundWindow() -eq $Window) { $WindowApi::SendAltEnter() }
    } elseif ($Game.Attempt -lt 2) {
        $Game.Attempt = 2
        $null = $WindowApi::MakeWindowed($Window)
    } else {
        $Game.Windowed = $true
        Write-Log "Could not switch to a window: $($Game.Path)"
        Stop-ConfigChanges $Game.Folder
    }
}

# Some games keep their display setting in their saves and fight a changed settings file.
# Such a file is restored when the game closes; the window is then only switched after the start.
function Stop-ConfigChanges([string]$GameFolder) {
    if (-not @((Get-WindowState).Values | Where-Object Dir -eq $GameFolder).Count) { return }
    Add-ListEntries $OwnSettingsFile $GameFolder
    Write-Log "Settings file not changed any more: $GameFolder"
}

function Move-GameToExternalScreen($Game, [IntPtr]$Window) {
    if ([System.Windows.Forms.Screen]::FromHandle($Window).DeviceName -eq $Game.Screen.DeviceName -or $WindowApi::IsStrip($Window)) { return }
    $success = $WindowApi::MoveToScreen($Window, $Game.Screen)
    Write-Log "Move to the external monitor, success = ${success}: $($Game.Path)"
}

function Set-GameStartSize($Game, [IntPtr]$Window) {
    if ($Game.FixedPicture -or (Get-ChosenSize $Game.Folder)) { return }   # a chosen size is done by Update-ChosenSize
    Complete-OriginalSize $Game $Window
    $target = $WindowApi::FitToScreen($Window)
    if (-not $target.IsEmpty) { $Game.SizeCheck = @{ Window = $Window; Target = $target; At = (Get-Date).AddSeconds(2) } }
}

# Sets the size chosen by the user soon after the start, also while the panel has the focus.
# Games may be busy or set their own size while loading, so it is tried again until it stays.
function Update-ChosenSize($Game) {
    $window = $Game.Window
    if ($Game.Sized -or $Game.FixedPicture -or -not $window) { return }
    $chosen = Get-ChosenSize $Game.Folder
    if (-not $chosen) { return }
    $now = Get-Date
    if ($Game.SizeWindow -ne $window) {
        $Game.SizeWindow = $window
        $Game.SizeSince = $now
        $Game.NextSize = $now.AddSeconds($SizeRetrySeconds)
        $Game.SizeTries = 0
        $Game.SizeBefore = $null
    }
    if ($now -gt $Game.Deadline) { Complete-ChosenSize $Game $chosen; return }
    if ($now -lt $Game.NextSize -or $WindowApi::IsMinimized($window) -or $WindowApi::IsFullscreen($window)) { return }
    $size = $WindowApi::GetClientSize($window)
    if ($size.IsEmpty) { return }
    $settled = ($now - $Game.SizeSince).TotalSeconds -ge $SettleSeconds
    $small = $size.Width -lt 640 -or $size.Height -lt 360   # maybe a splash screen or a launcher
    $moving = $Game.Screen -and -not $Game.Placed[$window]
    if (($small -or $moving) -and -not $settled) { return }

    Complete-OriginalSize $Game $window
    if (Test-SameSize $size $chosen.W $chosen.H) {
        if ($now -ge $Game.NextSize.AddSeconds($SettleSeconds - $SizeRetrySeconds)) { Complete-ChosenSize $Game $chosen }
    } elseif ($Game.SizeTries -ge $SizeAttempts -or ($Game.SizeBefore -and -not (Test-SameSize $size $Game.SizeBefore.Width $Game.SizeBefore.Height))) {
        Complete-ChosenSize $Game $chosen   # a third size comes from the user, who may be resizing the window
    } elseif ($WindowApi::ResizeClient($window, $chosen.W, $chosen.H)) {
        $Game.SizeTries++
        $Game.SizeBefore = $size
        $Game.NextSize = $now.AddSeconds($SizeRetrySeconds)
    }
}

function Complete-ChosenSize($Game, $Chosen) {
    $Game.Sized = $true
    $size = $WindowApi::GetClientSize($Game.Window)
    $success = Test-SameSize $size $Chosen.W $Chosen.H
    if ($success -and -not $Game.SizeTries) { return }   # the game started with this size
    Write-Log "Chosen size $($Chosen.W)x$($Chosen.H), attempts = $($Game.SizeTries), success = $success, now $($size.Width)x$($size.Height): $($Game.Path)"
}

# For the log, e.g. "window 2560x1440"
function Get-WindowDescription([IntPtr]$Window) {
    $size = $WindowApi::GetClientSize($Window)
    $mode = if ($WindowApi::IsFullscreen($Window)) { 'fullscreen' } else { 'window' }
    "$mode $($size.Width)x$($size.Height)"
}

# Games may ignore a size change, so the result is checked before it is logged.
function Confirm-GameSize($Game) {
    $check = $Game.SizeCheck
    if (-not $check -or (Get-Date) -lt $check.At) { return }
    $Game.SizeCheck = $null
    $size = $WindowApi::GetClientSize($check.Window)
    $success = Test-SameSize $size $check.Target.Width $check.Target.Height
    Write-Log "Window size $($check.Target.Width)x$($check.Target.Height), success = $success, now $($size.Width)x$($size.Height): $($Game.Path)"
}

# ---- Tray ----

function Add-MenuItem($Menu, [string]$Text, [scriptblock]$Action) {
    $item = New-Object System.Windows.Forms.ToolStripMenuItem -Property @{ Text = $Text; Tag = $Action; Padding = '0,3,0,3' }
    if ($Action) { $item.add_Click({ Invoke-Logged $this.Tag $this.Text }) }
    $null = $Menu.Items.Add($item)
    $item
}

function Update-TrayMenu {
    $menu = New-Object System.Windows.Forms.ContextMenuStrip
    $script:StatusItem = Add-MenuItem $menu ''
    $StatusItem.Enabled = $false
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $script:PinItem = Add-MenuItem $menu $Strings.PinWindow
    $panelItem = Add-MenuItem $menu "$($Strings.CurrentGame)..." { Show-GamePanel }
    $panelItem.Font = New-Object System.Drawing.Font($panelItem.Font, [System.Drawing.FontStyle]::Bold)
    $null = Add-MenuItem $menu "$($Strings.GameList)..." { Show-GameList }
    $null = Add-MenuItem $menu "$($Strings.Settings)..." { Show-SettingsWindow }
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = Add-MenuItem $menu $Strings.Exit { [System.Windows.Forms.Application]::Exit() }
    $menu.add_Opening({ Invoke-Logged { Update-PinMenu $PinItem } 'Listing windows' })
    $Tray.ContextMenuStrip = $menu
}

function Update-Language {
    if ((Get-LanguageCode $Settings.Language) -eq $LoadedLanguage) { return }
    Import-Strings
    Update-TrayMenu
    Update-TrayStatus
    if (Test-WindowOpen $script:Panel) { Close-GamePanel; Show-GamePanel -Auto:$Panel.Auto }
    if (Test-WindowOpen $script:ListWindow) {
        $bounds = $ListWindow.Form.RestoreBounds
        if ($ListWindow.Form.WindowState -eq 'Normal') { $bounds = $ListWindow.Form.Bounds }
        $ListWindow.Form.Close()
        Show-GameList
        $ListWindow.Form.Bounds = $bounds
    }
}

# Runs after the settings were saved.
function Update-AfterSettings {
    Update-Language
    $PollTimer.Interval = $Settings.PollSeconds * 1000
    if (Test-WindowOpen $script:Panel) { $Panel.ShowBox.Checked = $Settings.ShowPanel }
    $null = Invoke-Scan 'Settings changed'
    if (Test-WindowOpen $script:ListWindow) { Update-ListRows }
}

# After this, the folder of the tool can be deleted.
function Restore-GamesAndExit {
    if (-not (Confirm-Action $Strings.ConfirmRestore)) { return }
    Set-AutoStart $false   # it would change the games again
    if (Restore-AllGames) { Show-Message $Strings.OriginalsKept $null 'Warning' }
    [System.Windows.Forms.Application]::Exit()
}

function Limit-LogFile {
    if (-not (Test-Path -LiteralPath $LogFile)) { return }
    $lines = @(Get-Content -LiteralPath $LogFile -Encoding UTF8)
    if ($lines.Count -gt 1000) { Set-Content -LiteralPath $LogFile -Encoding UTF8 -Value $lines[-500..-1] }
}

# The tool starts hidden, and Windows hides its first window too.
# A dummy window takes that, so the first real one is visible.
function Reset-HiddenStart {
    $form = New-Object System.Windows.Forms.Form
    $null = $WindowApi::ShowWindow($form.Handle, 0)
    $form.Dispose()
}

function Start-Watcher {
    Reset-HiddenStart
    Invoke-Logged { Import-OldInstallation } 'Moving from the installed version'
    $mutex = New-Object Threading.Mutex($false, $MutexName)
    $owned = try { $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $true }
    if (-not $owned) { Show-Message $Strings.AlreadyRunning; return }

    Limit-LogFile
    Write-Log "Started $AppVersion"
    $script:Tray = New-Object System.Windows.Forms.NotifyIcon -Property @{ Icon = Get-TrayIcon; Text = "$AppName $AppVersion"; Visible = $true }
    try {
        Update-TrayMenu
        $Tray.add_MouseDoubleClick({ if ($_.Button -eq 'Left') { Invoke-Logged { Show-GamePanel } 'Opening the panel' } })

        $script:LastFullScan = Get-Date
        $null = Invoke-Scan 'Startup scan'
        $script:PollTimer = New-Object System.Windows.Forms.Timer -Property @{ Interval = [Math]::Max(10, $Settings.PollSeconds) * 1000 }
        $PollTimer.add_Tick({ Invoke-Logged { Invoke-Poll } 'Looking for new games' })
        Invoke-Logged { Invoke-Poll } 'Looking for new games'
        $PollTimer.Start()

        $script:WindowTimer = New-Object System.Windows.Forms.Timer -Property @{ Interval = 1000 }
        $WindowTimer.add_Tick({
            $WindowTimer.Stop()   # a slow step must not overlap with the next one
            Invoke-Logged { Invoke-WindowTick; Update-GamePanel } 'Window check'
            Invoke-Logged { Invoke-PinTick } 'Pin check'
            Invoke-Logged { Invoke-UpdateTick } 'Update check'
            $WindowTimer.Start()
        })
        $WindowTimer.Start()
        Start-UpdateCheck
        Invoke-Logged { Repair-AutoStart } 'Checking the start with Windows'

        [System.Windows.Forms.Application]::Run()
        Write-Log 'Stopped'
    } finally {
        Clear-WindowPins
        $Tray.Dispose()
        $mutex.ReleaseMutex()
    }
    if ($RestartNeeded) { Restart-App }
}
