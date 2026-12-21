# Shared building blocks for all windows.

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -LiteralPath "$RootDir\src\Native.cs" -ReferencedAssemblies System.Windows.Forms, System.Drawing
$WindowApi = [WindowKitty.WindowApi]
$null = $WindowApi::SetProcessDPIAware()
[System.Windows.Forms.Application]::EnableVisualStyles()
$LineColor = [System.Drawing.Color]::FromArgb(205, 205, 205)
$LinkColor = [System.Drawing.Color]::FromArgb(0, 92, 175)
$SelectionColor = [System.Drawing.Color]::FromArgb(217, 234, 249)

function Get-TrayIcon {
    New-Object System.Drawing.Icon($IconIco, [System.Windows.Forms.SystemInformation]::SmallIconSize)
}

function New-Control([string]$Type, $Parent, [hashtable]$Property = @{}) {
    $control = New-Object "System.Windows.Forms.$Type" -Property $Property
    if ($Parent) { $Parent.Controls.Add($control) }
    $control
}

function New-Label($Parent, [string]$Text, [hashtable]$Property = @{}) {
    New-Control 'Label' $Parent (@{ Text = $Text; AutoSize = $true; UseMnemonic = $false; Margin = '3,7,3,3' } + $Property)
}

function New-Note($Parent, [string]$Text, [int]$Width) {
    New-Label $Parent $Text @{ ForeColor = 'DimGray'; MaximumSize = "$Width,0" }
}

function New-CheckBox($Parent, [string]$Text, [bool]$Checked) {
    New-Control 'CheckBox' $Parent @{ Text = $Text; Checked = $Checked; AutoSize = $true; UseMnemonic = $false }
}

function New-Button($Parent, [string]$Text) {
    New-Control 'Button' $Parent @{ Text = $Text; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; Padding = '8,2,8,2'; UseMnemonic = $false }
}

# Arranges its controls itself, so texts of any language fit
function New-Stack($Parent, [string]$Direction) {
    New-Control 'FlowLayoutPanel' $Parent @{ FlowDirection = $Direction; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; WrapContents = $false; Margin = '0,0,0,0' }
}

function New-Font([float]$Size, [string]$Style = 'Regular') {
    New-Object System.Drawing.Font($Strings.FontName, $Size, [System.Drawing.FontStyle]$Style)
}

function New-Line($Parent, [hashtable]$Property = @{}) {
    New-Control 'Label' $Parent (@{ AutoSize = $false; Height = 1; BackColor = $LineColor } + $Property)
}

# A bold title with a line, and a stack for the controls below it
function New-Group($Parent, [string]$Text, [int]$Width) {
    $header = New-Control 'TableLayoutPanel' $Parent @{ ColumnCount = 2; Size = "$Width,28"; Margin = '0,6,0,0' }
    $null = $header.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle('AutoSize')))
    $null = $header.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle('Percent', 100)))
    $null = New-Label $header $Text @{ Font = New-Font 9 'Bold'; Anchor = 'Left' }
    $header.Controls[0].Margin = '3,3,3,3'
    $null = New-Line $header @{ Anchor = 'Left, Right' }
    New-Stack $Parent 'TopDown'
}

function New-Link($Parent, [string]$Text, [string]$Target) {
    New-Control 'LinkLabel' $Parent @{ Text = $Text; Tag = $Target; AutoSize = $true; UseMnemonic = $false; Margin = '3,10,15,3'; LinkBehavior = 'HoverUnderline'; LinkColor = $LinkColor }
}

function New-Form([string]$Text, [string]$Type = 'System.Windows.Forms.Form') {
    $form = New-Object $Type -Property @{
        Text          = $Text
        Icon          = Get-TrayIcon
        Font          = New-Font 9
        StartPosition = 'CenterScreen'
    }
    $form.SuspendLayout()
    $form
}

# Call after all controls are added: scales the layout to the screen DPI.
function Complete-Form($Form) {
    $Form.AutoScaleDimensions = New-Object System.Drawing.SizeF(96, 96)
    $Form.AutoScaleMode = 'Dpi'
    $Form.ResumeLayout($false)
    $Form.PerformLayout()
}

# A visible window does not resize its nested panels by itself.
function Update-Layout($Control) {
    foreach ($child in $Control.Controls) { Update-Layout $child }
    $Control.PerformLayout()
}

function Show-Message([string]$Text, $Owner, [string]$Icon = 'None') {
    $null = [System.Windows.Forms.MessageBox]::Show($Owner, $Text, $AppName, 'OK', $Icon)
}

function Confirm-Action([string]$Text) {
    [System.Windows.Forms.MessageBox]::Show($Text, $AppName, 'YesNo', 'Warning', 'Button2') -eq 'Yes'
}

# $Window is the state of a window: a hashtable with its Form.
function Test-WindowOpen($Window) { [bool]($Window -and -not $Window.Form.IsDisposed) }

function Show-Window($Window) {
    if ($Window.Form.WindowState -eq 'Minimized') { $Window.Form.WindowState = 'Normal' }
    $Window.Form.Show()
    $Window.Form.Activate()
}

function Limit-Text([string]$Text, [int]$Length) {
    if ($Text.Length -gt $Length) { $Text.Substring(0, $Length) + [char]0x2026 } else { $Text }
}

function Join-Names([string[]]$Names) {
    $text = ($Names | Select-Object -First 5) -join $Strings.ListSeparator
    if ($Names.Count -gt 5) { $Strings.AndMore -f $text, $Names.Count } else { $text }
}
