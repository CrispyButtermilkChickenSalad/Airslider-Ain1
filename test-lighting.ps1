$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("Airslider route " + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $suffix = [guid]::NewGuid().ToString('N')
    $shim = Join-Path $temp ("shim-$suffix.exe")
    $game = Join-Path $temp ("game-$suffix.exe")
    $runner = Join-Path $temp ("runner-$suffix.exe")
    & $compiler /nologo /target:winexe /define:TEST "/out:$runner" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "$PSScriptRoot\Airslider.cs" "$PSScriptRoot\Lighting.cs" "$PSScriptRoot\RouteTest.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test runner compilation failed.' }
    & $compiler /nologo /target:winexe /define:MOCK_SHIM "/out:$shim" /reference:System.Web.Extensions.dll "$PSScriptRoot\MockProcess.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Mock shim compilation failed.' }
    & $compiler /nologo /target:winexe "/out:$game" /reference:System.Web.Extensions.dll "$PSScriptRoot\MockProcess.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Mock game compilation failed.' }
    $socket = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback), 0
    $socket.Start()
    $port = $socket.LocalEndpoint.Port
    $socket.Stop()
    $arguments = '--route-self-test "' + $temp + '" "' + $shim + '" "' + $game + '" ' + $port
    $process = Start-Process -FilePath $runner -ArgumentList $arguments -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Lighting test failed: $([System.IO.File]::ReadAllText((Join-Path $temp 'error.txt')))" }
    Write-Host 'Mock lighting handoff, child tracking, restoration, and failure recovery passed.'
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force
}
