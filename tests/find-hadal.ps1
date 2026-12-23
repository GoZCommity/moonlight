. "$PSScriptRoot\mltest.ps1"
Add-Type @'
using System;using System.Runtime.InteropServices;using System.Text;using System.Collections.Generic;
public class EW{
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f,IntPtr l);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
 public delegate bool EnumProc(IntPtr h,IntPtr l);
 public static List<IntPtr> Find(string sub){var r=new List<IntPtr>();EnumWindows((h,l)=>{if(IsWindowVisible(h)){var s=new StringBuilder(300);GetWindowText(h,s,300);if(s.ToString().ToLower().Contains(sub.ToLower()))r.Add(h);}return true;},IntPtr.Zero);return r;}
}
'@
foreach($h in [EW]::Find('hadal')){ $r=[MLT.In]::Rect($h); $mon = if($r.L -lt 0){'MONITOR 2 (left)'}else{'MONITOR 1 (primary)'}; Write-Host ("HADAL hwnd={0} rect={1}  -> {2}" -f $h,$r.ToString(),$mon) }
