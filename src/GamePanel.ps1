# The "Current game" panel: shows what really happened to the game window and changes it.

$PanelSizes = [ordered]@{
    '16:9'  = '3200x1800', '2560x1440', '1920x1080', '1600x900', '1280x720'
    '16:10' = '2560x1600', '1920x1200'
    '4:3'   = '1920x1440', '1600x1200', '1200x900', '1024x768'
}
$NoteColors = @{ Info = 'DimGray'; Success = 'Green'; Problem = 'Firebrick' }
$SizeTolerance = 8

function Test-SameSize($Size, [int]$Width, [int]$Height) {
    [Math]::Abs($Size.Width - $Width) -le $SizeTolerance -and [Math]::Abs($Size.Height - $Height) -le $SizeTolerance
}

function Get-CurrentGame {
    $game = $TrackedGames[$CurrentGameId]
    if ($game -and $game.Window -and (Get-Process -Id $CurrentGameId -ErrorAction SilentlyContinue)) { $game }
}

function Close-GamePanel { if (Test-WindowOpen $script:Panel) { $Panel.Form.Close() } }

function Set-PanelNote([string]$Text, [string]$Level = 'Info') {
    $Panel.Note = @{ Text = $Text; Level = $Level }
}

function Invoke-PanelAction([scriptblock]$Action) {
    $game = Get-CurrentGame
    if (-not $game) { return }
    try { & $Action $game }
    catch {
        Write-Log "Panel action failed: $($_.Exception.Message)"
        Set-PanelNote ($Strings.ActionFailed -f $_.Exception.Message) 'Problem'
    }
    Update-GamePanel
}

function Show-GamePanel([switch]$Auto) {
    if (Test-WindowOpen $script:Panel) {
        if (-not $Auto) { $Panel.Auto = $false; Show-Window $Panel }
        return
    }
    $form = New-Form "$($Strings.CurrentGame) - $AppName" 'WindowKitty.QuietForm'
    $form.Quiet = $Auto
    $form.FormBorderStyle = 'FixedSingle'
    $form.MaximizeBox = $false
    $form.StartPosition = 'Manual'
    $form.TopMost = $true   # it shares the screen with the game, which would cover it
    $form.AutoSize = $true
    $form.AutoSizeMode = 'GrowAndShrink'
    $layout = New-Stack $form 'TopDown'
    $layout.Padding = '12,8,12,12'
    $script:Panel = @{ Form = $form; Auto = [bool]$Auto; GameId = 0; Screen = ''; Note = $null; Pending = $null; Saved = $null; SavedAt = [DateTime]::MinValue }

    $Panel.Game = New-Control 'Label' $layout @{ Size = '450,28'; Margin = '3,3,3,0'; AutoEllipsis = $true; UseMnemonic = $false; Font = New-Font 11 'Bold'; TextAlign = 'MiddleLeft' }
    $Panel.Result = New-Label $layout '' @{ MaximumSize = '450,0'; Font = New-Font 9 'Bold' }
    $fields = New-Control 'TableLayoutPanel' $layout @{ ColumnCount = 2; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; Margin = '0,3,0,3' }
    foreach ($name in 'Window', 'NextStart', 'Monitor', 'Gpu') {
        $null = New-Label $fields $Strings["Panel$name"] @{ ForeColor = 'DimGray' }
        $Panel[$name] = New-Control 'Label' $fields @{ Size = '350,20'; Margin = '3,7,3,3'; AutoEllipsis = $true; UseMnemonic = $false }
    }

    $group = New-Group $layout $Strings.ChangeWindow 460
    $row = New-Stack $group 'LeftToRight'
    $null = New-Label $row $Strings.Size
    $Panel.Size = New-Control 'ComboBox' $row @{ Width = 170; Margin = '3,5,3,3' }
    $Panel.Apply = New-Button $row $Strings.Apply
    $Panel.Original = New-Button $row $Strings.OriginalSize
    $row = New-Stack $group 'LeftToRight'
    $Panel.Keep = New-CheckBox $row $Strings.KeepSize $true
    $Panel.Keep.Anchor = 'Left'
    $Panel.Reset = New-Button $row $Strings.ResetSize
    $row = New-Stack $group 'LeftToRight'
    $Panel.Move = New-Button $row $Strings.MoveToOtherScreen
    $Panel.Pin = New-Button $row $Strings.PinGame
    $Panel.Ignore = New-Button $row $Strings.IgnoreGame
    $null = New-Line $layout @{ Width = 454; Margin = '3,10,3,6' }
    $Panel.ShowBox = New-CheckBox $layout $Strings.ShowPanel $Settings.ShowPanel

    $Panel.Apply.add_Click({ Invoke-PanelAction { Set-PanelGameSize $args[0] } })
    $Panel.Original.add_Click({ Invoke-PanelAction { Set-PanelOriginalSize $args[0] } })
    $Panel.Size.add_KeyDown({ if ($_.KeyCode -eq 'Return') { $_.SuppressKeyPress = $true; $Panel.Apply.PerformClick() } })
    $Panel.Reset.add_Click({ Invoke-PanelAction {
        Clear-ChosenSize $args[0].Folder
        $Panel.SavedAt = [DateTime]::MinValue
        Set-PanelNote $Strings.SizeReset
    } })
    $Panel.Move.add_Click({ Invoke-PanelAction { Move-GameToOtherScreen $args[0] } })
    $Panel.ScreenMenu = New-Object System.Windows.Forms.ContextMenuStrip
    $form.add_FormClosed({ $Panel.ScreenMenu.Dispose() })
    $Panel.Pin.add_Click({ Invoke-PanelAction { Switch-WindowPin $args[0].Window } })
    $Panel.Ignore.add_Click({ Invoke-PanelAction { Switch-GameIgnored $args[0] } })
    $Panel.ShowBox.add_CheckedChanged({
        $Settings.ShowPanel = $this.Checked
        if (Test-WindowOpen $script:SettingsWindow) { $SettingsWindow.Inputs.Panel.Checked = $this.Checked }
        Invoke-Logged { Save-Settings $Settings } 'Saving the settings'
    })

    # A longer status makes the panel higher; it must stay on the screen.
    $form.add_SizeChanged({
        $area = [System.Windows.Forms.Screen]::FromControl($this).WorkingArea
        if ($this.WindowState -eq 'Normal' -and $this.Bottom -gt $area.Bottom) { $this.Top = [Math]::Max($area.Top, $area.Bottom - $this.Height) }
    })

    Complete-Form $form
    Set-PanelLocation
    Update-GamePanel
    $form.Show()
}

function Set-PanelLocation {
    $game = Get-CurrentGame
    $screen = if ($game) { [System.Windows.Forms.Screen]::FromHandle($game.Window) } else { [System.Windows.Forms.Screen]::PrimaryScreen }
    $Panel.Screen = $screen.DeviceName
    $area = $screen.WorkingArea
    $Panel.Form.Location = New-Object System.Drawing.Point(($area.Right - $Panel.Form.Width - 16), ($area.Bottom - $Panel.Form.Height - 16))
}

function Move-GameToOtherScreen($Game) {
    if ($Game.AntiCheat) { Set-PanelNote $Strings.PanelAntiCheat; return }
    $current = [System.Windows.Forms.Screen]::FromHandle($Game.Window)
    $others = @([System.Windows.Forms.Screen]::AllScreens | Where-Object DeviceName -ne $current.DeviceName | Sort-Object { $_.Bounds.X }, { $_.Bounds.Y })
    if (-not $others.Count) { Set-PanelNote $Strings.NoOtherScreen; return }
    if ($others.Count -eq 1) { Move-GameToScreen $Game $others[0]; return }
    # With more monitors, the user chooses one
    $menu = $Panel.ScreenMenu
    foreach ($item in @($menu.Items)) { $item.Dispose() }
    $monitors = Get-ScreenMonitors
    foreach ($screen in $others) {
        $item = $menu.Items.Add((Get-ScreenDescription $screen $monitors $current))
        $item.Tag = $screen
        $item.add_Click({ $target = $this.Tag; Invoke-PanelAction { Move-GameToScreen $args[0] $target } })
    }
    $menu.Show($Panel.Move, 0, $Panel.Move.Height)
}

function Move-GameToScreen($Game, $Screen) {
    $Panel.Note = $null
    $null = $WindowApi::MoveToScreen($Game.Window, $Screen)
}

# The automatic steps stop at once; the panel buttons keep working.
function Switch-GameIgnored($Game) {
    $Game.UserIgnored = -not $Game.UserIgnored
    if ($Game.UserIgnored) { $Game.Deadline = [DateTime]::MinValue }
    Set-GameIgnored $Game.Folder $Game.UserIgnored
    $Panel.Note = $null
    $Panel.SavedAt = [DateTime]::MinValue
}

function Set-PanelGameSize($Game) {
    if ($Game.AntiCheat) { Set-PanelNote $Strings.PanelAntiCheat; return }
    $fullscreen = $Panel.Size.Text -eq $Strings.FullscreenOnce
    $width = $height = 0
    if (-not $fullscreen) {
        if ($Panel.Size.Text -notmatch '(\d{3,5})\s*[xX*\u00D7]\s*(\d{3,5})') { Set-PanelNote $Strings.SizeFormat; return }
        $width, $height = [int]$Matches[1], [int]$Matches[2]
        $bounds = [System.Windows.Forms.Screen]::FromHandle($Game.Window).Bounds
        if ($width -lt 320 -or $height -lt 240 -or $width -gt $bounds.Width -or $height -gt $bounds.Height) {
            Set-PanelNote ($Strings.SizeRange -f $bounds.Width, $bounds.Height)
            return
        }
    }
    Start-PanelChange $Game $width $height $fullscreen
}

function Set-PanelOriginalSize($Game) {
    if ($Game.AntiCheat) { Set-PanelNote $Strings.PanelAntiCheat; return }
    $size = Get-OriginalSize $Game
    if (-not $size) { Set-PanelNote $Strings.NoOriginalSize; return }
    $Panel.Size.Text = "$($size.Width)x$($size.Height)"
    Start-PanelChange $Game $size.Width $size.Height
}

function Start-PanelChange($Game, [int]$Width, [int]$Height, [bool]$Fullscreen) {
    $keep = $Panel.Keep.Checked -and -not $Game.FixedPicture
    if ($keep -and -not $Fullscreen) { Set-ChosenSize $Game.Folder $Width $Height; $Panel.SavedAt = [DateTime]::MinValue }
    Complete-OriginalSize $Game $Game.Window
    $Game.Windowed = $Game.Sized = $true   # the automatic steps must not undo this
    $Game.Fit = $false
    $Game.SizeCheck = $null
    if ($fullscreen) { $null = $WindowApi::MakeBorderless($Game.Window) }
    else {
        if ($WindowApi::IsFullscreen($Game.Window)) { $null = $WindowApi::MakeWindowed($Game.Window); Start-Sleep -Milliseconds 300 }
        $null = $WindowApi::ResizeClient($Game.Window, $width, $height)
    }
    $Panel.Pending = @{ Fullscreen = $fullscreen; W = $width; H = $height; Keep = $keep; At = (Get-Date).AddSeconds(1.5) }
    Set-PanelNote $Strings.Verifying
}

# Compares the window with the requested size once the game had time to react.
function Confirm-PanelChange($Size, [bool]$Fullscreen) {
    $request = $Panel.Pending
    if (-not $request -or (Get-Date) -lt $request.At) { return }
    $Panel.Pending = $null
    if ($request.Fullscreen) {
        if ($Fullscreen) { Set-PanelNote $Strings.FullscreenDone 'Success' } else { Set-PanelNote $Strings.FullscreenFailed 'Problem' }
    } elseif (-not $Fullscreen -and (Test-SameSize $Size $request.W $request.H)) {
        Set-PanelNote ($(if ($request.Keep) { $Strings.SizeDoneKept } else { $Strings.SizeDone }) -f $request.W, $request.H) 'Success'
    } else {
        $text = if ($request.Keep -and $Panel.Saved) { $Strings.SizeAfterRestart } else { $Strings.SizeFailed }
        Set-PanelNote ($text -f $Size.Width, $Size.Height) 'Problem'
    }
    Write-Log "Panel change of $($WindowApi::GetTitle((Get-CurrentGame).Window)): $($Panel.Note.Level), now $($Size.Width)x$($Size.Height)"
}

function Get-PanelStatus($Game, $Size, [bool]$Fullscreen, $Screen, $Chosen) {
    if ($Panel.Note) { return $Panel.Note }
    $info = if ($Game.AntiCheat) { $Strings.PanelAntiCheat }
        elseif ($Game.FixedPicture -and -not $Fullscreen) { $Strings.PanelFixedPicture }
        elseif ($Game.UserIgnored) { $Strings.PanelIgnored }
        elseif (Test-KeepFullscreen $Game.Path (Get-ListEntries $FullscreenFile)) { $Strings.PanelKeepFullscreen }
        elseif (-not $Settings.WindowedGames) { $Strings.PanelWindowedOff }
        elseif ($Fullscreen) { if ($Game.Windowed) { $Strings.PanelFullscreen } else { $Strings.PanelSwitching } }
    if ($info) { return @{ Text = $info; Level = 'Info' } }

    $target = if ($Chosen) { $Chosen } elseif ($Panel.Saved) { $Panel.Saved } else { Get-DefaultSize $Screen }
    # Without a saved size the window was scaled with its own aspect ratio, so one side is enough.
    $match = if ($Chosen -or $Panel.Saved) { Test-SameSize $Size $target.W $target.H } else {
        [Math]::Min([Math]::Abs($Size.Width - $target.W), [Math]::Abs($Size.Height - $target.H)) -le $SizeTolerance -and
            $Size.Width -le $target.W + $SizeTolerance -and $Size.Height -le $target.H + $SizeTolerance
    }
    if ($match) { @{ Text = $Strings.PanelOk; Level = 'Success' } }
    else { @{ Text = $Strings.PanelWrongSize -f $target.W, $target.H; Level = 'Problem' } }
}

function Update-GamePanel {
    if (-not (Test-WindowOpen $script:Panel)) { return }
    $game = Get-CurrentGame
    foreach ($name in 'Original', 'Move', 'Pin', 'Ignore') { $Panel[$name].Enabled = [bool]$game }
    if (-not $game) {
        foreach ($name in 'Size', 'Apply', 'Reset', 'Keep') { $Panel[$name].Enabled = $false }
        $Panel.GameId = 0
        $Panel.Game.Text = $Strings.NoGame
        foreach ($name in 'Window', 'Monitor', 'Gpu', 'NextStart') { $Panel[$name].Text = '-' }
        $Panel.Result.Text = $Strings.NoGameHint
        $Panel.Result.ForeColor = $NoteColors.Info
        return
    }

    $window = $game.Window
    $minimized = $WindowApi::IsMinimized($window)
    $fullscreen = $WindowApi::IsFullscreen($window)
    $size = $WindowApi::GetClientSize($window)
    $screen = [System.Windows.Forms.Screen]::FromHandle($window)
    $chosen = if (-not $game.FixedPicture) { Get-ChosenSize $game.Folder }
    foreach ($name in 'Size', 'Apply', 'Keep') { $Panel[$name].Enabled = -not $game.FixedPicture }
    $Panel.Reset.Enabled = [bool](Get-ChosenSize $game.Folder)

    if ($Panel.Screen -ne $screen.DeviceName -and -not $minimized) { Set-PanelLocation }
    if ($Panel.GameId -ne $CurrentGameId) {
        $Panel.GameId = $CurrentGameId
        $Panel.Note = $Panel.Pending = $null
        $Panel.SavedAt = [DateTime]::MinValue
        $Panel.Size.Items.Clear()
        foreach ($ratio in $PanelSizes.Keys) {
            foreach ($option in $PanelSizes[$ratio]) {
                $width, $height = [int[]]$option.Split('x')
                if ($width -le $screen.Bounds.Width -and $height -le $screen.Bounds.Height) { $null = $Panel.Size.Items.Add("$option  ($ratio)") }
            }
        }
        $null = $Panel.Size.Items.Add($Strings.FullscreenOnce)
        $Panel.Size.Text = if ($chosen) { "$($chosen.W)x$($chosen.H)" } else { "$($size.Width)x$($size.Height)" }
    }
    if (((Get-Date) - $Panel.SavedAt).TotalSeconds -ge 5) {
        $Panel.SavedAt = Get-Date
        $Panel.Saved = Get-SavedWindow $game.Folder
        $Panel.Gpu.Text = Get-GpuText (Get-GpuPreference $game.Path)
    }
    if (-not $minimized) { Confirm-PanelChange $size $fullscreen }   # a minimized window reports 0x0

    $topMost = $WindowApi::IsTopMost($window)
    $Panel.Pin.Text = if ($topMost) { $Strings.UnpinGame } else { $Strings.PinGame }
    $Panel.Ignore.Text = if ($game.UserIgnored) { $Strings.StopIgnoring } else { $Strings.IgnoreGame }
    $Panel.Ignore.Visible = -not $game.AntiCheat   # left alone anyway
    if ($topMost -and -not $Panel.Size.DroppedDown) { $WindowApi::RaiseTopMost($Panel.Form.Handle) }

    $Panel.Game.Text = Split-Path -Leaf $game.Folder
    $Panel.Window.Text = if ($minimized) { $Strings.Minimized } else {
        $format = if ($fullscreen) { $Strings.NowFullscreen } elseif ($WindowApi::IsResizable($window)) { $Strings.NowResizable } else { $Strings.NowFixed }
        $format -f $size.Width, $size.Height
    }
    $Panel.Monitor.Text = $(if ($screen.Primary) { $Strings.ScreenPrimary } else { $Strings.ScreenSecondary }) -f $screen.Bounds.Width, $screen.Bounds.Height
    $Panel.NextStart.Text = if ($chosen) { $Strings.NextChosen -f $chosen.W, $chosen.H }
        elseif ($game.FixedPicture) { $Strings.NextFixed }
        elseif (-not $Panel.Saved) { $Strings.NextUnknown }
        else { $(if ($Panel.Saved.Windowed) { $Strings.NextWindowed } else { $Strings.NextFullscreen }) -f $Panel.Saved.W, $Panel.Saved.H }

    if ($minimized) { return }   # the last status stays
    $status = Get-PanelStatus $game $size $fullscreen $screen $chosen
    $Panel.Result.Text = $status.Text
    $Panel.Result.ForeColor = $NoteColors[$status.Level]
}
