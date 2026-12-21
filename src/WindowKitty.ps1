<#
.SYNOPSIS
    Tray tool that pins windows on top and starts games windowed, on the external
    monitor and on the high-performance GPU.
.DESCRIPTION
    Without a switch the tray tool starts. Requires Windows 10/11 and Windows PowerShell 5.1.
.PARAMETER Install
    Copies the tool to %LOCALAPPDATA%, creates the shortcuts and starts it. Optional:
    without it the tool is portable and keeps its data in its own folder.
.PARAMETER Uninstall
    Removes the tool and optionally restores the original game settings.
.PARAMETER Preview
    Lists the programs that would be set to the high-performance GPU, without changing anything.
.PARAMETER Undo
    Returns all games on the high-performance GPU to "Let Windows decide".
#>
[CmdletBinding(DefaultParameterSetName = 'Watch')]
param(
    [Parameter(ParameterSetName = 'Watch')][switch]$Watch,
    [Parameter(ParameterSetName = 'Install', Mandatory)][switch]$Install,
    [Parameter(ParameterSetName = 'Uninstall', Mandatory)][switch]$Uninstall,
    [Parameter(ParameterSetName = 'Preview', Mandatory)][switch]$Preview,
    [Parameter(ParameterSetName = 'Undo', Mandatory)][switch]$Undo
)

$ErrorActionPreference = 'Stop'
$RootDir = Split-Path -Parent $PSScriptRoot

foreach ($name in 'Core', 'Games', 'WindowConfig', 'Interface', 'GameList', 'SettingsWindow', 'Pin', 'GamePanel', 'Watcher', 'Setup', 'Update') {
    . "$PSScriptRoot\$name.ps1"
}

switch ($PSCmdlet.ParameterSetName) {
    'Install'   { Install-App }
    'Uninstall' { Uninstall-App }
    'Preview'   {
        $paths = @(Set-GpuPreference (Find-GameExecutables (Get-ScanFolders)) -Preview)
        $paths
        $Strings.PreviewResult -f $paths.Count
    }
    'Undo'      {
        $paths = @(Set-GpuPreference (Get-HighPerformancePaths) -Undo)
        $paths
        $Strings.UndoResult -f $paths.Count
    }
    default     { Start-Watcher }
}
