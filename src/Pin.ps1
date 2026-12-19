# Keeps any window on top: hotkey, tray menu and game panel all end up here.

$PinnedWindows = @{}
$ActiveHotKey = ''
$WorkingHotKey = ''   # shown in the menu, empty while the hotkey is off or taken

function Show-Flash([IntPtr]$Window, [string]$Text, [bool]$Success) {
    if ($script:Flash) { $Flash.Close() }
    $form = New-Object WindowKitty.QuietForm -Property @{
        FormBorderStyle = 'None'; ShowInTaskbar = $false; StartPosition = 'Manual'; TopMost = $true
        BackColor = if ($Success) { '32, 120, 72' } else { '70, 70, 70' }
    }
    $label = New-Label $form $Text @{ ForeColor = 'White'; Padding = '16,10,16,10'; Font = New-Object System.Drawing.Font($Strings.FontName, 12) }
    $label.Location = New-Object System.Drawing.Point(0, 0)
    $form.ClientSize = $label.PreferredSize
    $area = [System.Windows.Forms.Screen]::FromHandle($Window).WorkingArea
    $form.Location = New-Object System.Drawing.Point(($area.X + [int](($area.Width - $form.Width) / 2)), ($area.Y + 60))
    $timer = New-Object System.Windows.Forms.Timer -Property @{ Interval = 1500; Tag = $form }
    $timer.add_Tick({ $this.Stop(); $this.Tag.Close(); $this.Dispose() })
    $script:Flash = $form
    $form.Show()
    $timer.Start()
}

function Set-WindowPin([IntPtr]$Window, [bool]$Pin) {
    $title = Limit-Text $WindowApi::GetTitle($Window) 30
    $processId = $WindowApi::GetProcessId($Window)
    if ($Pin) {
        $folder = Get-GameFolder $WindowApi::GetProcessPath($processId) (Get-ScanFolders)
        if ($folder -and (Test-AntiCheat $folder)) {
            Write-Log "Not pinned because of anti-cheat: $title"
            Show-Flash $Window $Strings.PinAntiCheat $false
            return
        }
    }
    $success = $WindowApi::SetTopMost($Window, $Pin)
    if (-not $Pin) { $PinnedWindows.Remove($Window) } elseif ($success) { $PinnedWindows[$Window] = $processId }
    $text = if (-not $success) { $Strings.PinFailed } elseif ($Pin) { $Strings.Pinned } else { $Strings.Unpinned }
    Write-Log "Pin = $Pin, success = ${success}: $title"
    Show-Flash $Window ($text -f $title) ($success -and $Pin)
}

function Switch-WindowPin([IntPtr]$Window) {
    $Window = $WindowApi::GetRootOwner($Window)
    if ($Window -eq [IntPtr]::Zero -or $WindowApi::IsShell($Window)) { return }
    Set-WindowPin $Window (-not $WindowApi::IsTopMost($Window))
}

function Clear-WindowPins {
    foreach ($window in @($PinnedWindows.Keys)) {
        if ($WindowApi::IsAlive($window, $PinnedWindows[$window])) { $null = $WindowApi::SetTopMost($window, $false) }
    }
    $PinnedWindows.Clear()
}

function Update-HotKey {
    if ($Settings.TopKey -eq $ActiveHotKey) { return }
    $script:ActiveHotKey = $Settings.TopKey
    if (-not $script:HotKeyWindow) {
        $script:HotKeyWindow = New-Object WindowKitty.HotKeyWindow
        $HotKeyWindow.add_Pressed({ Invoke-Logged { Switch-WindowPin $WindowApi::GetForegroundWindow() } 'Pinning' })
    }
    $modifiers, $key = $HotKeys[$ActiveHotKey]
    $registered = $HotKeyWindow.Register($modifiers, $key)
    $script:WorkingHotKey = if ($registered -and $key) { $ActiveHotKey } else { '' }
    if (-not $registered) {
        Write-Log "Hotkey $ActiveHotKey is used by another program"
        Show-Notification $Strings.HotKeyFailedTitle ($Strings.HotKeyFailed -f $ActiveHotKey)
    }
}

# Some windows drop the topmost flag by themselves, so it is set again.
function Invoke-PinTick {
    Update-HotKey
    foreach ($window in @($PinnedWindows.Keys)) {
        if (-not $WindowApi::IsAlive($window, $PinnedWindows[$window])) { $PinnedWindows.Remove($window) }
        elseif (-not $WindowApi::IsTopMost($window)) { $null = $WindowApi::SetTopMost($window, $true) }
    }
}

function Update-PinMenu($Item) {
    $Item.Text = if ($WorkingHotKey) { "$($Strings.PinWindow) ($WorkingHotKey)" } else { $Strings.PinWindow }
    $Item.DropDownItems.Clear()
    foreach ($window in $WindowApi::GetOpenWindows([uint32]$PID)) {
        $entry = New-Object System.Windows.Forms.ToolStripMenuItem -Property @{
            Text = (Limit-Text $window.Title 48).Replace('&', '&&'); Checked = $window.TopMost; Tag = $window.Handle
        }
        $entry.add_Click({ $handle = $this.Tag; Invoke-Logged { Switch-WindowPin $handle } 'Pinning' })
        $null = $Item.DropDownItems.Add($entry)
    }
    $null = $Item.DropDownItems.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $clear = New-Object System.Windows.Forms.ToolStripMenuItem -Property @{ Text = $Strings.UnpinAll; Enabled = $PinnedWindows.Count -gt 0 }
    $clear.add_Click({ Invoke-Logged { Clear-WindowPins } 'Unpinning' })
    $null = $Item.DropDownItems.Add($clear)
}
