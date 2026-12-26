' Revit realtime dashboard launcher - start PowerShell hidden (no console window)
Set fso = CreateObject("Scripting.FileSystemObject")
Set ws = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
ws.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & dir & "\check_revit_hang.ps1""", 0, False