# Shared building blocks for all windows.

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -LiteralPath "$RootDir\src\Native.cs" -ReferencedAssemblies System.Windows.Forms, System.Drawing
$WindowApi = [WindowKitty.WindowApi]
$null = $WindowApi::SetProcessDPIAware()
[System.Windows.Forms.Application]::EnableVisualStyles()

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

function New-Group($Parent, [string]$Text, [int]$Width) {
    $group = New-Control 'GroupBox' $Parent @{ Text = $Text; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'; MinimumSize = "$Width,0"; Padding = '10,6,10,6' }
    $stack = New-Stack $group 'TopDown'
    $stack.Dock = 'Fill'
    $stack
}

function New-Form([string]$Text, [string]$Type = 'System.Windows.Forms.Form') {
    $form = New-Object $Type -Property @{
        Text          = $Text
        Icon          = Get-TrayIcon
        Font          = New-Object System.Drawing.Font($Strings.FontName, 9)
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
