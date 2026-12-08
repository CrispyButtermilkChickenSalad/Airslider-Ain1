$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1"
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("Airslider test " + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $batch = Join-Path $temp 'test launch.bat'
    [System.IO.File]::WriteAllText($batch, "@echo off`r`ncd > result.txt`r`nexit /b 0`r`n")
    $process = Start-Process -FilePath "$PSScriptRoot\Airslider.exe" -ArgumentList @('--self-test', ('"' + $batch + '"')) -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        $errorFile = Join-Path ([System.IO.Path]::GetTempPath()) 'Airslider-selftest-error.txt'
        throw "Self-test failed: $([System.IO.File]::ReadAllText($errorFile))"
    }
    $actual = [System.IO.File]::ReadAllText((Join-Path $temp 'result.txt')).Trim()
    if ($actual -ne $temp) { throw "Wrong batch working directory: $actual" }
    Write-Host 'All tests passed.'
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force
}
