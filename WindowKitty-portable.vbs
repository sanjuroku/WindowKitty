' Starts the tray tool without showing a console window.
Set files = CreateObject("Scripting.FileSystemObject")
script = files.GetParentFolderName(WScript.ScriptFullName) & "\src\WindowKitty.ps1"
If files.FileExists(script) Then
    CreateObject("WScript.Shell").Run "powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File """ & script & """ -Watch", 0, False
Else
    MsgBox "Please extract the whole ZIP file first, then open WindowKitty-portable in the new folder.", vbExclamation, "WindowKitty"
End If
