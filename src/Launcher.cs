// WindowKitty.exe: starts src\WindowKitty.ps1 without showing a console window.
// Built with the compiler of Windows, in this folder:
// %SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /win32icon:..\assets\icon.ico /out:..\WindowKitty.exe Launcher.cs
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("WindowKitty")]
[assembly: AssemblyProduct("WindowKitty")]
[assembly: AssemblyDescription("Starts WindowKitty")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Launcher
{
    [STAThread]
    static void Main()
    {
        string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "src", "WindowKitty.ps1");
        if (!File.Exists(script))
        {
            MessageBox.Show("Please extract the whole ZIP file first, then open WindowKitty in the new folder.",
                "WindowKitty", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -File \"" + script + "\" -Watch",
                WorkingDirectory = Path.GetTempPath(),   // the folder can be moved or deleted
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "WindowKitty", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
