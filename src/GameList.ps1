# The game list window.

# Entries are written as \Game\ so that excluding "Clue" does not exclude "ClueCluedo".
function Add-ListEntries([string]$File, [string[]]$GameFolders) {
    $lines = @(Read-ListFile $File)
    $new = @($GameFolders | ForEach-Object { "\$(Split-Path -Leaf $_)\" } | Where-Object { $lines -notcontains $_ })
    Set-Content -LiteralPath $File -Encoding UTF8 -Value ($lines + $new)
}

function Remove-ListEntries([string]$File, [string[]]$GameFolders) {
    $names = foreach ($folder in $GameFolders) {
        $name = Split-Path -Leaf $folder
        $name
        "\$name\"
        (Get-ChildItem -LiteralPath $folder -Recurse -Filter *.exe -File -ErrorAction SilentlyContinue).Name
    }
    $lines = @(Read-ListFile $File | Where-Object { $names -notcontains $_.Trim() })
    Set-Content -LiteralPath $File -Encoding UTF8 -Value $lines
}

function Set-GameIgnored([string[]]$GameFolders, [bool]$Ignored) {
    if ($Ignored) {
        Add-ListEntries $IgnoreFile $GameFolders
        Restore-WindowedConfig
    } else {
        Remove-ListEntries $IgnoreFile $GameFolders
        if ($Settings.WindowedGames) { $null = Set-WindowedConfig $GameFolders }
    }
    Write-Log "Left alone by the user = ${Ignored}: $($GameFolders -join '; ')"
}

# Choosing a mode in the list also ends "leave alone".
function Set-GameWindowMode([string[]]$GameFolders, [bool]$Windowed) {
    Remove-ListEntries $IgnoreFile $GameFolders
    if ($Windowed) {
        Remove-ListEntries $FullscreenFile $GameFolders
        if ($Settings.WindowedGames) { $null = Set-WindowedConfig $GameFolders }
    } else {
        Add-ListEntries $FullscreenFile $GameFolders
        Restore-WindowedConfig
    }
    Write-Log "Window mode set by the user, windowed = ${Windowed}: $($GameFolders -join '; ')"
}

function Set-GameGpuMode([string[]]$GameFolders, [bool]$HighPerformance) {
    if ($HighPerformance) {
        Remove-ListEntries $GpuExcludeFile $GameFolders
        $null = Set-GpuPreference (Find-GameExecutables $GameFolders) -Force
    } else {
        Add-ListEntries $GpuExcludeFile $GameFolders
        $scanFolders = @(Get-ScanFolders)
        $null = Set-GpuPreference (Get-HighPerformancePaths | Where-Object { $GameFolders -contains (Get-GameFolder $_ $scanFolders) }) -Undo
    }
    Write-Log "GPU set by the user, high performance = ${HighPerformance}: $($GameFolders -join '; ')"
}

function New-GameRow([string]$GameFolder, [string]$Program, [string]$Path, [string]$Preference, [string]$Mode) {
    [pscustomobject]@{
        Game    = Split-Path -Leaf $GameFolder
        Program = $Program
        Gpu     = Get-GpuText $Preference
        Window  = $Strings["Mode$Mode"]
        Path    = $Path
        Folder  = $GameFolder
        High    = $Preference -match $HighPerformanceValue
        Mode    = $Mode
    }
}

# Includes games that were excluded or changed before.
function Get-GameRows([string[]]$Only) {
    $scanFolders = @(Get-ScanFolders)
    $keepFullscreen = @(Get-ListEntries $FullscreenFile)
    $listed = $keepFullscreen + @(Get-ListEntries $GpuExcludeFile) + @(Get-ListEntries $IgnoreFile)
    $changed = @((Get-WindowState).Values | ForEach-Object { $_.Dir } | Sort-Object -Unique)
    $modes = @{}
    $rows = @(foreach ($path in Get-GpuPrograms) {
        $folder = Get-GameFolder $path $scanFolders
        if ($Only -and $Only -notcontains $folder) { continue }
        if (-not $modes.ContainsKey($folder)) { $modes[$folder] = Get-WindowMode $folder $keepFullscreen }
        New-GameRow $folder (Split-Path -Leaf $path) $path (Get-GpuPreference $path) $modes[$folder]
    })
    $rows += foreach ($folder in Get-GameFolders) {
        if ($modes.ContainsKey($folder) -or $folder -match $WallpaperPattern) { continue }
        $show = if ($Only) { $Only -contains $folder } else { $changed -contains $folder -or (Test-PathMatch "$folder\" $listed) }
        if ($show) { New-GameRow $folder '' $folder '' (Get-WindowMode $folder $keepFullscreen) }
    }
    $rows | Sort-Object Game, Program
}

$GpuFilters = [ordered]@{
    FilterAll        = ''
    GpuHigh          = 'High = true'
    FilterNotHighGpu = 'High = false'
}
$WindowFilters = [ordered]@{
    FilterAll      = ''
    ModeWindowed   = "Mode IN ('Windowed', 'Pending')"
    ModeAtStartup  = "Mode = 'AtStartup'"
    ModeFullscreen = "Mode = 'Fullscreen'"
    FilterIgnored  = "Mode IN ('Ignored', 'AntiCheat', 'Wallpaper')"
}
$IgnoredModes = 'Ignored', 'AntiCheat', 'Wallpaper'
$ListColumns = [ordered]@{ Game = 22; Window = 27; Gpu = 14; Program = 17; Path = 40 }
$ListActions = [ordered]@{
    ModeWindowed   = { Set-GameWindowMode $args[0] $true }
    ModeFullscreen = { Set-GameWindowMode $args[0] $false }
    IgnoreGames    = { Set-GameIgnored $args[0] $true }   # ended by choosing a window mode
    UseHighGpu     = { Set-GameGpuMode $args[0] $true }
    UseAutoGpu     = { Set-GameGpuMode $args[0] $false }
}

function Update-ListCount {
    $view = $ListWindow.Table.DefaultView
    $games = @($view | ForEach-Object { $_['Folder'] } | Sort-Object -Unique).Count
    $ListWindow.Count.Text = $Strings.GameCount -f $games, $view.Count
}

function Update-ListFilter {
    $conditions = @(@($GpuFilters.Values)[$ListWindow.GpuFilter.SelectedIndex], @($WindowFilters.Values)[$ListWindow.WindowFilter.SelectedIndex])
    if ($ListWindow.Search.Text) {
        $pattern = $ListWindow.Search.Text.Replace("'", "''") -replace '([\[\]*%])', '[$1]'
        $conditions += "(Game LIKE '%$pattern%' OR Program LIKE '%$pattern%')"
    }
    $ListWindow.Table.DefaultView.RowFilter = ($conditions | Where-Object { $_ }) -join ' AND '
    Update-ListCount
}

function Update-ListRows([string[]]$Only, [switch]$Scan) {
    $form, $table = $ListWindow.Form, $ListWindow.Table
    $ListWindow.Count.Text = $Strings.Loading
    $form.UseWaitCursor = $true
    $form.Refresh()
    try {
        if ($Scan) { $null = Invoke-Scan 'Game list refreshed' }
        $rows = @(Get-GameRows $Only)
        $table.BeginLoadData()
        foreach ($old in @($table.Rows | Where-Object { -not $Only -or $Only -contains $_['Folder'] })) { $table.Rows.Remove($old) }
        foreach ($row in $rows) {
            $new = $table.NewRow()
            foreach ($property in $row.PSObject.Properties) { $new[$property.Name] = $property.Value }
            $table.Rows.Add($new)
        }
        $table.EndLoadData()
    } finally { $form.UseWaitCursor = $false }
    Update-ListCount
}

# Runs one of $ListActions for the selected games.
function Invoke-ListAction([string]$Name) {
    $form, $grid = $ListWindow.Form, $ListWindow.Grid
    $selected = @($grid.SelectedRows | ForEach-Object { $_.Cells['Folder'].Value } | Sort-Object -Unique)
    if (-not $selected.Count) { Show-Message $Strings.SelectFirst $form; return }
    $firstRow = $grid.FirstDisplayedScrollingRowIndex
    try { & $ListActions[$Name] $selected }
    catch {
        Write-Log "Game list action failed: $($_.Exception.Message)"
        Show-Message ($Strings.ActionFailed -f $_.Exception.Message) $form 'Warning'
    }
    Update-ListRows $selected
    foreach ($row in $grid.Rows) { $row.Selected = $selected -contains $row.Cells['Folder'].Value }
    if ($firstRow -ge 0 -and $firstRow -lt $grid.Rows.Count) { $grid.FirstDisplayedScrollingRowIndex = $firstRow }

    if ($Name -eq 'ModeWindowed' -and -not $Settings.WindowedGames) { Show-Message $Strings.WindowedIsOff $form; return }
    $file = @{ ModeWindowed = $FullscreenFile; UseHighGpu = $GpuExcludeFile }[$Name]
    if (-not $file) { return }
    $entries = @(Get-ListEntries $file)
    $blocked = @($selected | Where-Object { Test-PathMatch "$_\" $entries } | ForEach-Object { Split-Path -Leaf $_ })
    if ($blocked.Count) { Show-Message ($Strings.StillExcluded -f ($blocked -join "`r`n"), $file) $form }
}

function New-ListFilter($Parent, [string]$Text, $Filters) {
    $null = New-Label $Parent $Text
    $box = New-Control 'ComboBox' $Parent @{ Width = 150; DropDownStyle = 'DropDownList'; Margin = '3,6,12,3' }
    $box.Items.AddRange([object[]]@($Filters.Keys | ForEach-Object { $Strings[$_] }))
    $box.SelectedIndex = 0
    $box.add_SelectedIndexChanged({ Update-ListFilter })
    $box
}

function Show-GameList {
    if (Test-WindowOpen $script:ListWindow) { Show-Window $ListWindow; return }
    $form = New-Form "$($Strings.GameList) - $AppName"
    $table = New-Object System.Data.DataTable
    $script:ListWindow = @{ Form = $form; Table = $table }
    $grid = $ListWindow.Grid = New-Control 'DataGridView' $form @{
        Dock = 'Fill'; ReadOnly = $true; AllowUserToAddRows = $false; AllowUserToDeleteRows = $false; RowHeadersVisible = $false
        SelectionMode = 'FullRowSelect'; AutoSizeColumnsMode = 'Fill'; ColumnHeadersHeightSizeMode = 'AutoSize'
        BorderStyle = 'None'; CellBorderStyle = 'None'; ColumnHeadersBorderStyle = 'None'; EnableHeadersVisualStyles = $false; BackgroundColor = 'White'
    }
    $grid.RowTemplate.Height = $form.Font.Height + 12
    $grid.DefaultCellStyle.SelectionBackColor = $SelectionColor
    $grid.DefaultCellStyle.SelectionForeColor = 'Black'
    $grid.DefaultCellStyle.Padding = '6,0,0,0'
    $header = $grid.ColumnHeadersDefaultCellStyle
    $header.BackColor = $header.SelectionBackColor = 'White'
    $header.Font = New-Font 9 'Bold'
    $header.Padding = '6,6,0,6'
    # Games that are left alone are gray
    $grid.add_RowPrePaint({
        $row = $this.Rows[$_.RowIndex]
        $color = if ($IgnoredModes -contains $row.Cells['Mode'].Value) { [System.Drawing.Color]::DimGray } else { [System.Drawing.Color]::Black }
        if ($row.DefaultCellStyle.ForeColor -ne $color) { $row.DefaultCellStyle.ForeColor = $row.DefaultCellStyle.SelectionForeColor = $color }
    })
    $bars = New-Control 'TableLayoutPanel' $form @{ Dock = 'Top'; ColumnCount = 2; AutoSize = $true; Padding = '6,6,6,6' }
    $null = $bars.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle('Percent', 100)))
    $null = $bars.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle('AutoSize')))
    $searchBar, $searchEnd, $actionBar, $actionEnd = foreach ($anchor in 'Left, Right', 'Right', 'Left, Right', 'Right') {
        New-Control 'FlowLayoutPanel' $bars @{ Anchor = $anchor; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; Margin = '0,2,0,2' }
    }
    $searchEnd.WrapContents = $actionEnd.WrapContents = $false

    $null = New-Label $searchBar $Strings.Search
    $ListWindow.Search = New-Control 'TextBox' $searchBar @{ Width = 160; Margin = '3,6,12,3' }
    $ListWindow.GpuFilter = New-ListFilter $searchBar $Strings.FilterGpu $GpuFilters
    $ListWindow.WindowFilter = New-ListFilter $searchBar $Strings.FilterWindow $WindowFilters
    $ListWindow.Count = New-Label $searchEnd ''
    $ListWindow.Count.ForeColor = 'DimGray'
    $refresh = New-Button $searchEnd $Strings.Refresh
    $refresh.add_Click({ Invoke-Logged { Update-ListRows -Scan } 'Refreshing the game list' })

    $null = New-Label $actionBar $Strings.SelectedGames
    foreach ($name in $ListActions.Keys) {
        $button = New-Button $actionBar $Strings[$name]
        $button.Tag = $name
        if ($name -eq 'UseHighGpu') { $button.Margin = '15,3,3,3' }   # window modes | GPU
        $button.add_Click({ Invoke-Logged { Invoke-ListAction $this.Tag } 'Game list' })
    }
    $null = New-Label $actionBar $Strings.SelectSeveral @{ ForeColor = 'DimGray' }
    $gpuSettings = New-Button $actionEnd $Strings.OpenGpuSettings
    $gpuSettings.add_Click({ Start-Process 'ms-settings:display-advancedgraphics' })

    $searchBar, $searchEnd, $actionBar | ForEach-Object { $_.Controls } | Where-Object { $_ -is [System.Windows.Forms.Label] } | ForEach-Object { $_.Margin = '3,9,3,3' }   # in line with the buttons

    foreach ($name in @($ListColumns.Keys) + 'Folder', 'Mode') { $null = $table.Columns.Add($name) }
    $null = $table.Columns.Add('High', [bool])
    $table.DefaultView.Sort = 'Game, Program'
    $grid.add_DataBindingComplete({
        foreach ($column in $this.Columns) {
            $column.Visible = $ListColumns.Contains($column.Name)
            if ($column.Visible) { $column.HeaderText = $Strings["Column$($column.Name)"]; $column.FillWeight = $ListColumns[$column.Name] }
        }
    })
    $grid.DataSource = $table
    $ListWindow.Search.add_TextChanged({ Update-ListFilter })

    # Large libraries take a few seconds, so the window is shown first.
    $form.add_Shown({ Invoke-Logged { Update-ListRows } 'Loading the game list' })
    $form.add_FormClosed({ Invoke-Logged { Update-TrayStatus } 'Updating the tray' })
    $form.ClientSize = New-Object System.Drawing.Size(1120, 660)
    Complete-Form $form
    Show-Window $ListWindow
}
