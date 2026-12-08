$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Windows .NET Framework compiler not found: $compiler"
}
& $compiler /nologo /target:winexe /optimize+ /out:Airslider.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll Airslider.cs Lighting.cs
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
