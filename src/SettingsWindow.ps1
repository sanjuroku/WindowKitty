# The settings window.

function New-ChoiceRow($Parent, [string]$Text, [string[]]$Items, [int]$Selected) {
    $row = New-Stack $Parent 'LeftToRight'
    $null = New-Label $row $Text @{ MinimumSize = '250,0' }
    $box = New-Control 'ComboBox' $row @{ Width = 190; DropDownStyle = 'DropDownList' }
    $box.Items.AddRange([object[]]$Items)
    $box.SelectedIndex = [Math]::Max(0, $Selected)
    $box
}

$PollChoices = 30, 60, 300
$ScanChoices = 0, 1, 3, 6, 24

function Get-SettingsDraft {
    @{
        Settings  = $Settings
        AutoStart = Test-AutoStart
        Folders   = @(Get-ListEntries $ExtraFoldersFile)
    }
}

function Read-SettingsDraft($Inputs) {
    @{
        Settings  = [pscustomobject][ordered]@{
            Language            = @($Languages.Keys)[$Inputs.Language.SelectedIndex]
            NotifyNewGames      = $Inputs.Notify.Checked
            PollSeconds         = $PollChoices[$Inputs.Poll.SelectedIndex]
            FullScanHours       = $ScanChoices[$Inputs.Scan.SelectedIndex]
            SkipWallpaperEngine = $Inputs.Wallpaper.Checked
            BackupKeep          = [int]$Inputs.Backup.Value
            HighGpuGames        = $Inputs.Gpu.Checked
            WindowedGames       = $Inputs.Windowed.Checked
            GameScreen          = $Inputs.ScreenIds[$Inputs.Screen.SelectedIndex]
            ShowPanel           = $Inputs.Panel.Checked
            TopKey              = @($HotKeys.Keys)[$Inputs.HotKey.SelectedIndex]
        }
        AutoStart = $Inputs.AutoStart.Checked
        Folders   = @($Inputs.Folders.Items)
    }
}

function Save-SettingsDraft($Draft) {
    Set-Content -LiteralPath $ExtraFoldersFile -Encoding UTF8 -Value $Draft.Folders
    Save-Settings $Draft.Settings
    if ($IsInstalled) { Set-AutoStart $Draft.AutoStart }
    Write-Log 'Settings saved'
}

# Switches the language at once. Other changes in the window stay unsaved.
function Set-Language {
    $form, $inputs = $SettingsWindow.Form, $SettingsWindow.Inputs
    $draft = Read-SettingsDraft $inputs
    $new = $Settings.PSObject.Copy()
    $new.Language = $draft.Settings.Language
    Save-Settings $new
    Update-Language
    Write-Log "Language set to $($new.Language)"

    $form.SuspendLayout()
    $old = @($form.Controls)
    $form.Controls.Clear()
    $old | ForEach-Object { $_.Dispose() }
    Add-SettingsControls $form $draft $inputs
    Complete-Form $form
    Update-Layout $form
    $form.Activate()
}

function Add-SettingsControls($Form, $Draft, [hashtable]$Inputs) {
    $width = 520
    $values = $Draft.Settings
    $Form.Text = "$AppName $AppVersion - $($Strings.Settings)"
    $Form.Font = New-Object System.Drawing.Font($Strings.FontName, 9)
    $layout = New-Control 'TableLayoutPanel' $Form @{ ColumnCount = 2; RowCount = 2; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; Padding = '8,8,8,8' }
    $left = New-Stack $layout 'TopDown'
    $right = New-Stack $layout 'TopDown'

    $group = New-Group $left $Strings.General ($width + 26)
    $languageNames = $Languages.Keys | ForEach-Object { if ($_ -eq 'auto') { $Strings.LanguageAuto } else { $Languages[$_] } }
    $Inputs.Language = New-ChoiceRow $group $Strings.Language $languageNames ([Array]::IndexOf(@($Languages.Keys), $values.Language))
    $Inputs.Apply = New-Button $Inputs.Language.Parent $Strings.Apply
    $Inputs.Apply.Margin = '3,0,3,0'
    $Inputs.Apply.Visible = $false
    $Inputs.Language.add_SelectedIndexChanged({ $SettingsWindow.Inputs.Apply.Visible = @($Languages.Keys)[$this.SelectedIndex] -ne $Settings.Language })
    # Started after the click, because the button itself is replaced.
    $Inputs.Apply.add_Click({ $null = $SettingsWindow.Form.BeginInvoke([Action]{ Invoke-Logged { Set-Language } 'Changing the language' }) })
    $Inputs.Poll = New-ChoiceRow $group $Strings.PollInterval ($PollChoices | ForEach-Object { $Strings["Poll$_"] }) ([Array]::IndexOf($PollChoices, [int]$values.PollSeconds))
    $Inputs.Scan = New-ChoiceRow $group $Strings.ScanInterval ($ScanChoices | ForEach-Object { if ($_) { $Strings.EveryHours -f $_ } else { $Strings.Off } }) ([Array]::IndexOf($ScanChoices, [int]$values.FullScanHours))
    $row = New-Stack $group 'LeftToRight'
    $null = New-Label $row $Strings.BackupKeep @{ MinimumSize = '250,0' }
    $Inputs.Backup = New-Control 'NumericUpDown' $row @{ Width = 70; Minimum = 1; Maximum = 200; Value = [Math]::Min(200, [Math]::Max(1, $values.BackupKeep)) }
    $Inputs.AutoStart = New-CheckBox $group $Strings.AutoStart $Draft.AutoStart
    $Inputs.AutoStart.Enabled = $IsInstalled
    $Inputs.Notify = New-CheckBox $group $Strings.NotifyNewGames $values.NotifyNewGames
    $Inputs.Gpu = New-CheckBox $group $Strings.HighGpuGames $values.HighGpuGames
    $null = New-Note $group $Strings.HighGpuNote $width

    $group = New-Group $left $Strings.ScanScope ($width + 26)
    $null = New-Label $group $Strings.SteamLibraries
    $libraries = @(Get-SteamLibraries)
    $null = New-Note $group $(if ($libraries.Count) { $libraries -join '    ' } else { $Strings.SteamNotFound }) $width
    $null = New-Label $group $Strings.OtherFolders
    $row = New-Stack $group 'LeftToRight'
    $Inputs.Folders = New-Control 'ListBox' $row @{ Size = "$($width - 110),70"; HorizontalScrollbar = $true }
    $Inputs.Folders.Items.AddRange([object[]]$Draft.Folders)
    $buttons = New-Stack $row 'TopDown'
    $addButton = New-Button $buttons $Strings.Add
    $addButton.add_Click({
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog -Property @{ Description = $Strings.ChooseFolder }
        $items = $SettingsWindow.Inputs.Folders.Items
        if ($dialog.ShowDialog($SettingsWindow.Form) -eq 'OK' -and -not $items.Contains($dialog.SelectedPath)) { $null = $items.Add($dialog.SelectedPath) }
    })
    $removeButton = New-Button $buttons $Strings.Remove
    $removeButton.add_Click({ $list = $SettingsWindow.Inputs.Folders; if ($list.SelectedIndex -ge 0) { $list.Items.RemoveAt($list.SelectedIndex) } })
    $Inputs.Wallpaper = New-CheckBox $group $Strings.SkipWallpaperEngine $values.SkipWallpaperEngine

    $group = New-Group $right $Strings.WindowAndMonitor ($width + 26)
    $Inputs.Windowed = New-CheckBox $group $Strings.WindowedGames $values.WindowedGames
    $null = New-Note $group $Strings.WindowedNote $width
    $monitors = Get-ScreenMonitors
    $screens = @([System.Windows.Forms.Screen]::AllScreens | Sort-Object { $_.Bounds.X }, { $_.Bounds.Y })
    $Inputs.ScreenIds = @('External', 'Primary') + @($screens | ForEach-Object { $WindowApi::GetMonitorId($_.DeviceName) })
    $names = @($Strings.ScreenExternal, $Strings.ScreenPrimaryChoice) + @($screens | ForEach-Object { Get-ScreenDescription $_ $monitors })
    if ($Inputs.ScreenIds -notcontains $values.GameScreen) { $Inputs.ScreenIds += $values.GameScreen; $names += $Strings.ScreenAbsent }
    $Inputs.Screen = New-ChoiceRow $group $Strings.GameScreen $names ([Array]::IndexOf($Inputs.ScreenIds, [string]$values.GameScreen))
    $Inputs.Screen.Width = 250
    $Inputs.Panel = New-CheckBox $group $Strings.ShowPanel $values.ShowPanel

    $group = New-Group $right $Strings.PinWindow ($width + 26)
    $hotKeyNames = $HotKeys.Keys | ForEach-Object { if ($_ -eq 'Off') { $Strings.Off } else { $_ } }
    $Inputs.HotKey = New-ChoiceRow $group $Strings.HotKey $hotKeyNames ([Array]::IndexOf(@($HotKeys.Keys), $values.TopKey))
    $null = New-Note $group $Strings.PinNote $width

    $links = New-Stack $layout 'LeftToRight'
    foreach ($link in @{ Text = $Strings.OpenBackups; Tag = $BackupDir }, @{ Text = $Strings.OpenLog; Tag = $LogFile }) {
        $control = New-Control 'LinkLabel' $links ($link + @{ AutoSize = $true; Margin = '6,10,12,3' })
        $control.add_LinkClicked({ Invoke-Item -LiteralPath $this.Tag })
    }
    $restoreLink = New-Control 'LinkLabel' $links @{ Text = "$($Strings.RestoreAndExit)..."; AutoSize = $true; Margin = '6,10,12,3' }
    $restoreLink.add_LinkClicked({ Invoke-Logged { Restore-GamesAndExit } 'Restoring the games' })
    $buttons = New-Stack $layout 'LeftToRight'
    $buttons.Anchor = 'Right'
    $saveButton = New-Button $buttons $Strings.Save
    $saveButton.add_Click({
        try {
            Save-SettingsDraft (Read-SettingsDraft $SettingsWindow.Inputs)
        } catch {
            Write-Log "Saving the settings failed: $($_.Exception.Message)"
            Show-Message ($Strings.ActionFailed -f $_.Exception.Message) $SettingsWindow.Form 'Warning'
            return
        }
        $SettingsWindow.Form.Close()
        Invoke-Logged { Update-AfterSettings } 'Applying the settings'
    })
    $cancelButton = New-Button $buttons $Strings.Cancel
    $cancelButton.add_Click({ $SettingsWindow.Form.Close() })
    $Form.CancelButton = $cancelButton
}

function Show-SettingsWindow {
    if (-not (Test-WindowOpen $script:SettingsWindow)) {
        $form = New-Form ''
        $form.FormBorderStyle = 'FixedDialog'
        $form.MaximizeBox = $false
        $form.MinimizeBox = $false
        $form.AutoSize = $true
        $form.AutoSizeMode = 'GrowAndShrink'
        $script:SettingsWindow = @{ Form = $form; Inputs = @{} }
        Add-SettingsControls $form (Get-SettingsDraft) $SettingsWindow.Inputs
        Complete-Form $form
    }
    Show-Window $SettingsWindow
}
