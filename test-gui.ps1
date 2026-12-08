$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TestWindow {
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
}
'@
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("Airslider UI " + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $temp 'Airslider-Ain1') -Force | Out-Null
$process = $null
try {
    $batch = Join-Path $temp 'test launch.bat'
    [System.IO.File]::WriteAllText($batch, "@echo off`r`necho launched>marker.txt`r`nexit /b 0`r`n")
    $escaped = [System.Security.SecurityElement]::Escape($batch)
    $xml = "<?xml version='1.0'?><Settings><Chuni>$escaped</Chuni><Umiguri>$escaped</Umiguri><Preset>OpeNITHM / Tasoller</Preset><AutoUmiguriLighting>false</AutoUmiguriLighting><Previous>65</Previous><Next>73</Next><Start>71</Start></Settings>"
    $settingsFile = Join-Path $temp 'Airslider-Ain1\settings.xml'
    [System.IO.File]::WriteAllText($settingsFile, $xml)
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = Join-Path $PSScriptRoot 'Airslider.exe'
    $start.UseShellExecute = $false
    $start.Arguments = '--settings "' + $settingsFile + '"'
    $process = [System.Diagnostics.Process]::Start($start)
    for ($i = 0; $i -lt 60 -and $process.MainWindowHandle -eq 0; $i++) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw 'Application exited before showing a window.' }
    }
    if ($process.MainWindowHandle -eq 0) { throw 'Application window did not appear.' }
    if ($process.MainWindowTitle -ne 'Airslider Ain1 - alternate settings') { throw 'Test settings were not selected; refusing to send input.' }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $controls = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $list = $controls | Where-Object { $_.Current.ClassName -like 'WindowsForms10.LISTBOX*' } | Select-Object -First 1
    if ($null -eq $list) { throw 'Game list not found.' }
    $listHandle = [IntPtr]$list.Current.NativeWindowHandle
    $nextButton = $controls | Where-Object { $_.Current.Name -eq 'Next' -and $_.Current.ClassName -like 'WindowsForms10.BUTTON*' } | Select-Object -First 1
    if ($null -eq $nextButton) { throw 'Next button not found.' }
    function Press-Key([int]$key) {
        [TestWindow]::SendMessage($process.MainWindowHandle, 0x100, [IntPtr]$key, [IntPtr]::Zero) | Out-Null
        [TestWindow]::SendMessage($process.MainWindowHandle, 0x101, [IntPtr]$key, [IntPtr]::Zero) | Out-Null
    }
    Press-Key 0x49
    if ([TestWindow]::SendMessage($listHandle, 0x188, [IntPtr]::Zero, [IntPtr]::Zero).ToInt32() -ne 1) { throw 'Slider right did not select UMIGURI.' }
    Start-Sleep -Milliseconds 400
    Press-Key 0x41
    if ([TestWindow]::SendMessage($listHandle, 0x188, [IntPtr]::Zero, [IntPtr]::Zero).ToInt32() -ne 0) { throw 'Slider left did not select CHUNITHM.' }
    Start-Sleep -Milliseconds 400
    Press-Key 0x28
    if ([TestWindow]::SendMessage($listHandle, 0x188, [IntPtr]::Zero, [IntPtr]::Zero).ToInt32() -ne 1) { throw 'Keyboard down did not select UMIGURI.' }
    Start-Sleep -Milliseconds 400
    Press-Key 0x26
    if ([TestWindow]::SendMessage($listHandle, 0x188, [IntPtr]::Zero, [IntPtr]::Zero).ToInt32() -ne 0) { throw 'Keyboard up did not select CHUNITHM.' }
    [TestWindow]::SendMessage([IntPtr]$nextButton.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    if ([TestWindow]::SendMessage($listHandle, 0x188, [IntPtr]::Zero, [IntPtr]::Zero).ToInt32() -ne 1) { throw 'Mouse button did not select UMIGURI.' }
    Start-Sleep -Milliseconds 400
    Press-Key 0x47
    for ($i = 0; $i -lt 40 -and -not (Test-Path -LiteralPath (Join-Path $temp 'marker.txt')); $i++) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path -LiteralPath (Join-Path $temp 'marker.txt'))) { throw 'Slider centre did not launch the test batch.' }
    if (-not [TestWindow]::IsIconic($process.MainWindowHandle)) { throw 'Launcher did not minimize after starting the game.' }
    Write-Host 'GUI slider, keyboard, mouse, and harmless launch passed.'
}
finally {
    if ($null -ne $process -and -not $process.HasExited) {
        $process.CloseMainWindow() | Out-Null
        if (-not $process.WaitForExit(3000)) { Stop-Process -Id $process.Id }
    }
    Remove-Item -LiteralPath $temp -Recurse -Force
}
