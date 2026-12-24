# Builds WindowKitty.exe in this folder.
# Needs the .NET SDK for its compiler. The program itself only needs .NET Framework 4.8, which is part of Windows.
$ErrorActionPreference = 'Stop'
$sdk = (dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.*)\]$', '$2\$1'
$framework = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$references = @('mscorlib', 'System', 'System.Core', 'System.Data', 'System.Drawing', 'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Management',
    'System.Runtime', 'System.Runtime.InteropServices.WindowsRuntime', 'System.Runtime.WindowsRuntime', 'System.Web.Extensions', 'System.Windows.Forms', 'System.Xml' | ForEach-Object { "$framework\$_.dll" }) +
    ('Foundation', 'Data', 'UI' | ForEach-Object { "$env:SystemRoot\System32\WinMetadata\Windows.$_.winmd" })
$arguments = @('-nologo', '-noconfig', '-nostdlib+', '-langversion:latest', '-optimize+', '-deterministic+', '-warn:4', '-codepage:65001', '-target:winexe', '-main:WindowKitty.Program',
    "-out:$PSScriptRoot\WindowKitty.exe", "-win32icon:$PSScriptRoot\assets\icon.ico") +
    ($references | ForEach-Object { "-reference:$_" }) +
    (Get-ChildItem "$PSScriptRoot\locales\*.txt", "$PSScriptRoot\assets\icon.*" | ForEach-Object { "-resource:$($_.FullName),$($_.Name)" }) +
    (Get-ChildItem "$PSScriptRoot\src\*.cs").FullName
dotnet "$sdk\Roslyn\bincore\csc.dll" $arguments
if ($LASTEXITCODE) { throw 'The build failed.' }
