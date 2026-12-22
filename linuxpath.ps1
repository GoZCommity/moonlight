# Right-click "Copy Linux path": C:\Users\me\file.txt -> /c/Users/me/file.txt (on the clipboard)
param([string]$Path)
Set-Clipboard ('/' + $Path.Substring(0, 1).ToLower() + ($Path.Substring(2) -replace '\\', '/'))
