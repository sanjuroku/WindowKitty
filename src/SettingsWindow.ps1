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
            CheckUpdates        = $Inputs.Updates.Checked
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
    $Form.Text = "$($Strings.Settings) - $AppName $AppVersion"
    $Form.Font = New-Font 9
    $layout = New-Control 'TableLayoutPanel' $Form @{ ColumnCount = 1; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; Padding = '14,6,14,12' }
    $columns = New-Stack $layout 'LeftToRight'
    $left = New-Stack $columns 'TopDown'
    $left.Margin = '0,0,24,0'
    $right = New-Stack $columns 'TopDown'
    $null = New-Line $layout @{ Anchor = 'Left, Right'; Margin = '3,14,3,8' }
    $footer = New-Control 'TableLayoutPanel' $layout @{ ColumnCount = 2; AutoSize = $true; Anchor = 'Left, Right'; Margin = '0,0,0,0' }
    $null = $footer.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle('Percent', 100)))

    $group = New-Group $left $Strings.General ($width + 26)
    $languageNames = $Languages.Keys | ForEach-Object { if ($_ -eq 'auto') { $Strings.LanguageAuto } else { $Languages[$_] } }
    $Inputs.Language = New-ChoiceRow $group $Strings.Language $languageNames ([Array]::IndexOf(@($Languages.Keys), $values.Language))
    $Inputs.Apply = New-Button $Inputs.Language.Parent $Strings.Apply
    $Inputs.Apply.Margin = '3,0,3,0'
    $Inputs.Apply.Visible = $false
    $Inputs.Language.add_SelectedIndexChanged({ $SettingsWindow.Inputs.Apply.Visible = @($Languages.Keys)[$this.SelectedIndex] -ne $Settings.Language })
    # Started after the click, because the button itself is replaced.
    $Inputs.Apply.add_Click({ $null = $SettingsWindow.Form.BeginInvoke([Action]{ Invoke-Logged { Set-Language } 'Changing the language' }) })
    $row = New-Stack $group 'LeftToRight'
    $null = New-Label $row $Strings.BackupKeep @{ MinimumSize = '250,0' }
    $Inputs.Backup = New-Control 'NumericUpDown' $row @{ Width = 70; Minimum = 1; Maximum = 200; Value = [Math]::Min(200, [Math]::Max(1, $values.BackupKeep)) }
    $Inputs.AutoStart = New-CheckBox $group $Strings.AutoStart $Draft.AutoStart
    $Inputs.AutoStart.Enabled = $IsInstalled
    $Inputs.Updates = New-CheckBox $group $Strings.CheckUpdates $values.CheckUpdates

    $group = New-Group $left $Strings.WindowAndMonitor ($width + 26)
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

    $group = New-Group $left $Strings.PinWindow ($width + 26)
    $hotKeyNames = $HotKeys.Keys | ForEach-Object { if ($_ -eq 'Off') { $Strings.Off } else { $_ } }
    $Inputs.HotKey = New-ChoiceRow $group $Strings.HotKey $hotKeyNames ([Array]::IndexOf(@($HotKeys.Keys), $values.TopKey))
    $null = New-Note $group $Strings.PinNote $width

    $group = New-Group $right $Strings.PanelGpu ($width + 26)
    $Inputs.Gpu = New-CheckBox $group $Strings.HighGpuGames $values.HighGpuGames
    $null = New-Note $group $Strings.HighGpuNote $width

    $group = New-Group $right $Strings.ScanScope ($width + 26)
    $Inputs.Poll = New-ChoiceRow $group $Strings.PollInterval ($PollChoices | ForEach-Object { $Strings["Poll$_"] }) ([Array]::IndexOf($PollChoices, [int]$values.PollSeconds))
    $Inputs.Scan = New-ChoiceRow $group $Strings.ScanInterval ($ScanChoices | ForEach-Object { if ($_) { $Strings.EveryHours -f $_ } else { $Strings.Off } }) ([Array]::IndexOf($ScanChoices, [int]$values.FullScanHours))
    $Inputs.Notify = New-CheckBox $group $Strings.NotifyNewGames $values.NotifyNewGames
    $Inputs.Wallpaper = New-CheckBox $group $Strings.SkipWallpaperEngine $values.SkipWallpaperEngine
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

    $links = New-Stack $footer 'LeftToRight'
    foreach ($link in @($Strings.OpenBackups, $BackupDir), @($Strings.OpenLog, $LogFile), @($Strings.OpenGitHub, $ProjectPage)) {
        $control = New-Link $links $link[0] $link[1]
        $control.add_LinkClicked({ Invoke-Logged { Start-Process $this.Tag } 'Opening the link' })
    }
    $restoreLink = New-Link $links "$($Strings.RestoreAndExit)..."
    $restoreLink.add_LinkClicked({ Invoke-Logged { Restore-GamesAndExit } 'Restoring the games' })
    $buttons = New-Stack $footer 'LeftToRight'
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
