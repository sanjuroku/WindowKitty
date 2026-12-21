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
    $Update.Release = @{ Version = $version; Url = $asset.browser_download_url; Hash = $asset.digest.Substring(7) }
}

function Show-UpdateWindow {
    $form = New-Form "$($Strings.UpdateTitle) - $AppName"
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false
    $form.AutoSize = $true
    $form.AutoSizeMode = 'GrowAndShrink'
    $Update.Window = @{ Form = $form }
    $stack = New-Stack $form 'TopDown'
    $stack.Padding = '12,10,12,10'
    $Update.Window.Text = New-Label $stack ($Strings.UpdateAvailable -f $Update.Release.Version, $AppVersion) @{ MaximumSize = '400,0'; Font = New-Font 9 'Bold' }
    $null = New-Note $stack $Strings.UpdateNote 400
    $link = New-Link $stack $Strings.UpdateChanges $ReleasePage
    $link.add_LinkClicked({ Invoke-Logged { Start-Process $this.Tag } 'Opening the link' })
    $buttons = New-Stack $stack 'LeftToRight'
    $buttons.Anchor = 'Right'
    $Update.Window.Install = New-Button $buttons $Strings.UpdateNow
    $Update.Window.Install.add_Click({ Invoke-Logged { Start-UpdateDownload } 'Starting the update' })
    $later = New-Button $buttons $Strings.UpdateLater
    $later.add_Click({ $Update.Window.Form.Close() })
    $form.CancelButton = $later
    $form.ActiveControl = $later   # a key pressed by chance must not start the update
    Complete-Form $form
    Show-Window $Update.Window
}

function Set-UpdateText([string]$Text, [bool]$CanInstall) {
    $Update.Window.Text.Text = $Text
    $Update.Window.Install.Enabled = $CanInstall
    Update-Layout $Update.Window.Form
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
        Install-Update "$($Update.Folder)\files" $Update.Release.Version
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
