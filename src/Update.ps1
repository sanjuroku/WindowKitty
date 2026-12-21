# Looks for a newer release on GitHub after the start and installs it if the user agrees.

$ReleaseApi = 'https://api.github.com/repos/sanjuroku/WindowKitty/releases/latest'
$ReleasePage = "$ProjectPage/releases/latest"
$ReleaseFiles = "$ProjectPage/releases/download/"
$UpdateRetrySeconds = 60   # the network may not be ready right after Windows starts
$UpdateAttempts = 3
$Update = @{ Job = $null; Release = $null; Attempt = 0; NextCheck = [DateTime]::MaxValue; Window = $null }

# Both scripts run in the background, so a slow connection never blocks the windows.
$ReadRelease = {
    param($Url)
    $ErrorActionPreference = 'Stop'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 'Tls12'
    Invoke-RestMethod $Url -UseBasicParsing -UserAgent 'WindowKitty' -TimeoutSec 20
}
$GetPackage = {
    param($Url, $Hash, $Folder)
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 'Tls12'
    $null = New-Item -ItemType Directory -Path $Folder
    Invoke-WebRequest $Url -UseBasicParsing -UserAgent 'WindowKitty' -TimeoutSec 60 -OutFile "$Folder\package.zip"
    if ((Get-FileHash -LiteralPath "$Folder\package.zip" -Algorithm SHA256).Hash -ne $Hash) { throw 'The download is damaged.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory("$Folder\package.zip", "$Folder\files")
}

function Start-UpdateJob([string]$Name, [scriptblock]$Script, [object[]]$Arguments) {
    $shell = [PowerShell]::Create().AddScript($Script.ToString())
    $Arguments | ForEach-Object { $null = $shell.AddArgument($_) }
    $Update.Job = @{ Name = $Name; Shell = $shell; Handle = $shell.BeginInvoke() }
}

function Start-UpdateCheck {
    if ($Settings.CheckUpdates -and -not (Test-Path -LiteralPath "$RootDir\.git")) { $Update.NextCheck = Get-Date }
}

# Called every second
function Invoke-UpdateTick {
    $job = $Update.Job
    if ($job) {
        if (-not $job.Handle.IsCompleted) { return }
        $Update.Job = $null
        $problem = $null
        try { $result = $job.Shell.EndInvoke($job.Handle) | Select-Object -First 1 }
        catch { $problem = $_.Exception.GetBaseException().Message }
        finally { $job.Shell.Dispose() }
        if ($job.Name -eq 'Check') { Complete-UpdateCheck $result $problem } else { Complete-UpdateDownload $problem }
    } elseif ((Get-Date) -ge $Update.NextCheck) {
        $Update.NextCheck = [DateTime]::MaxValue
        $Update.Attempt++
        Start-UpdateJob 'Check' $ReadRelease $ReleaseApi
    } elseif ($Update.Release -and -not $Update.Window -and -not $TrackedGames.Count) {   # never during a game
        Show-UpdateWindow
    }
}

function Complete-UpdateCheck($Response, [string]$Problem) {
    if ($Problem) {
        Write-Log "Looking for a new version failed: $Problem"
        if ($Update.Attempt -lt $UpdateAttempts) { $Update.NextCheck = (Get-Date).AddSeconds($UpdateRetrySeconds) }
        return
    }
    $version = $Response.tag_name -replace '^v'
    if ($version -notmatch '^\d+(\.\d+){1,3}$' -or [version]$version -le [version]$AppVersion) { return }
    $asset = $Response.assets | Where-Object { $_.name -eq "$AppName.zip" } | Select-Object -First 1
    if (-not $asset -or -not $asset.browser_download_url.StartsWith($ReleaseFiles) -or $asset.digest -notmatch '^sha256:[0-9a-f]{64}$') {
        Write-Log "Version $version has no usable download"
        return
    }
    Write-Log "Version $version is available"
    $Update.Release = @{ Version = $version; Url = $asset.browser_download_url; Hash = $asset.digest.Substring(7); Notes = Get-ReleaseNotes ([string]$Response.body) }
}

# The notes hold the same list in four languages, in the order of $Languages. Returns the part in the current one.
function Get-ReleaseNotes([string]$Body) {
    $lines = @($Body -split '\r?\n' | Where-Object { $_.Trim() })
    $codes = @($Languages.Keys | Where-Object { $_ -ne 'auto' })
    if ($lines.Count % $codes.Count -eq 0) {
        $count = $lines.Count / $codes.Count
        $lines = @($lines | Select-Object -Skip ($count * [Array]::IndexOf($codes, $LoadedLanguage)) -First $count)
    }
    ($lines -replace '^\s*[-*]\s+', "$([char]0x2022) ") -join "`n`n"
}

function Show-UpdateWindow {
    $form = New-Form "$($Strings.UpdateTitle) - $AppName"
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false
    $Update.Window = @{ Form = $form }
    $area = $Update.Window.Area = New-Control 'Panel' $form @{ Padding = '15,0,15,14'; Visible = $false }
    $frame = New-Control 'Panel' $area @{ Dock = 'Fill'; BackColor = 'White'; BorderStyle = 'FixedSingle'; Padding = '6,5,0,5' }
    $notes = $Update.Window.Notes = New-Control 'RichTextBox' $frame @{ Dock = 'Fill'; ReadOnly = $true; ScrollBars = 'Vertical'; BackColor = 'White'; BorderStyle = 'None' }
    $notes.Text = (@($Update.Release.Notes, $ReleasePage) | Where-Object { $_ }) -join "`n`n"   # links are found by the control
    $notes.add_LinkClicked({ $link = $_.LinkText; Invoke-Logged { Start-Process $link } 'Opening the link' })
    $stack = $Update.Window.Stack = New-Stack $form 'TopDown'
    $stack.Padding = '12,10,12,10'
    $Update.Window.Text = New-Label $stack ($Strings.UpdateAvailable -f $Update.Release.Version, $AppVersion) @{ MaximumSize = '400,0'; Font = New-Font 9 'Bold' }
    (New-Note $stack $Strings.UpdateNote 400).MinimumSize = '400,0'   # sets the width of the window
    $Update.Window.Link = New-Link $stack '' ''
    $Update.Window.Link.add_LinkClicked({ Invoke-Logged { Set-UpdateNotes (-not $Update.Window.Area.Visible) } 'Showing the changes' })
    $buttons = New-Stack $stack 'LeftToRight'
    $buttons.Anchor = 'Right'
    $Update.Window.Install = New-Button $buttons $Strings.UpdateNow
    $Update.Window.Install.add_Click({ Invoke-Logged { Start-UpdateDownload } 'Starting the update' })
    $later = New-Button $buttons $Strings.UpdateLater
    $later.add_Click({ $Update.Window.Form.Close() })
    $form.CancelButton = $later
    $form.ActiveControl = $later   # a key pressed by chance must not start the update
    Complete-Form $form
    Set-UpdateNotes $false
    $form.add_SizeChanged({ if ($this.WindowState -ne 'Minimized') { Update-NotesArea } })
    Show-Window $Update.Window
}

# Without the notes the window has a fixed size, with them it can be resized.
function Set-UpdateNotes([bool]$Visible) {
    $window = $Update.Window
    $form = $window.Form
    $window.Link.Text = "$($Strings.UpdateChanges) $([char]$(if ($Visible) { 0x25B4 } else { 0x25BE }))"
    $window.Area.Visible = $Visible
    $form.MinimumSize = [System.Drawing.Size]::Empty
    $form.FormBorderStyle = if ($Visible) { 'Sizable' } else { 'FixedDialog' }
    $form.ClientSize = $window.Stack.Size
    if ($Visible) {
        $line = $form.Font.Height
        $form.MinimumSize = New-Object System.Drawing.Size($form.Width, ($form.Height + 5 * $line))
        $form.Height += 8 * $line
    }
    Update-NotesArea
}

# The notes take the space below the rest, so they grow with the window.
function Update-NotesArea {
    $window = $Update.Window
    $top = $window.Stack.Height
    $size = $window.Form.ClientSize
    $window.Area.SetBounds(0, $top, $size.Width, [Math]::Max(0, $size.Height - $top))
}

function Set-UpdateText([string]$Text, [bool]$CanInstall) {
    $Update.Window.Text.Text = $Text
    $Update.Window.Install.Enabled = $CanInstall
    Update-Layout $Update.Window.Form
    if ($Update.Window.Area.Visible) { Update-NotesArea } else { $Update.Window.Form.ClientSize = $Update.Window.Stack.Size }
}

function Start-UpdateDownload {
    Set-UpdateText $Strings.UpdateDownloading $false
    $Update.Folder = Join-Path ([IO.Path]::GetTempPath()) "$AppName-$([Guid]::NewGuid())"
    Start-UpdateJob 'Download' $GetPackage $Update.Release.Url, $Update.Release.Hash, $Update.Folder
}

function Complete-UpdateDownload([string]$Problem) {
    try {
        if (-not (Test-WindowOpen $Update.Window)) { return }   # closed meanwhile: not now
        if ($Problem) { throw $Problem }
        $files = "$($Update.Folder)\files"
        if (Test-Path -LiteralPath "$files\$AppName") { $files = "$files\$AppName" }   # the package holds one folder
        Install-Update $files $Update.Release.Version
    } catch {
        Write-Log "The update failed: $($_.Exception.Message)"
        Set-UpdateText $Strings.UpdateFailed $true
        return
    } finally {
        Invoke-Logged { Remove-Files $Update.Folder } 'Removing the download'
    }
    Write-Log "Updated from $AppVersion to $($Update.Release.Version)"
    Show-Notification $AppName ($Strings.Updated -f $Update.Release.Version)
    $script:RestartNeeded = $true
    [System.Windows.Forms.Application]::Exit()
}

# Replaces the program files, not the data. If anything fails, the old files are put back.
function Install-Update([string]$Source, [string]$Version) {
    $core = Get-Content -LiteralPath "$Source\src\Core.ps1" -Raw -Encoding UTF8
    if (-not $core.Contains("`$AppVersion = '$Version'")) { throw 'The download is not the expected version.' }
    $installed = $RootDir -eq $InstallDir
    $names = if ($installed) { @($ProgramItems) + "$AppName-portable.vbs" } else { (Get-ChildItem -LiteralPath $Source).Name }
    $missing = @($names) + "$AppName-portable.vbs" | Where-Object { -not (Test-Path -LiteralPath "$Source\$_") }
    if ($missing) { throw "The download is incomplete: $($missing -join ', ')" }

    $backup = "$RootDir\old-version"
    Remove-Files $backup
    $null = New-Item -ItemType Directory -Path $backup
    $replaced = @()
    try {
        foreach ($name in $names) {
            $target = if ($installed -and $name -like '*-portable.vbs') { Split-Path -Leaf $Launcher } else { $name }
            if (Test-Path -LiteralPath "$RootDir\$target") { [IO.Directory]::Move("$RootDir\$target", "$backup\$target") }   # all or nothing, unlike Move-Item
            $replaced += $target
            Copy-Item -LiteralPath "$Source\$name" -Destination "$RootDir\$target" -Recurse
        }
    } catch {
        foreach ($target in $replaced) {
            Remove-Files "$RootDir\$target"
            if (Test-Path -LiteralPath "$backup\$target") { [IO.Directory]::Move("$backup\$target", "$RootDir\$target") }
        }
        Remove-Files $backup
        throw
    }
    Invoke-Logged { Remove-Files $backup } 'Removing the old version'
    if ($installed) { Invoke-Logged { Set-ItemProperty -Path $UninstallKey -Name DisplayVersion -Value $Version } 'Updating the entry in the installed apps' }
}

function Restart-App {
    $file = if ($RootDir -eq $InstallDir) { $Launcher } else { "$RootDir\$AppName-portable.vbs" }
    Start-Process "$env:SystemRoot\System32\wscript.exe" -ArgumentList "`"$file`""
}
