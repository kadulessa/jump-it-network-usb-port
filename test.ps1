# Teste local (sem controles e sem vJoy): envia por 127.0.0.1 usando controle e saída simulados.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $PSScriptRoot 'dist\selftest.exe'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$files = @('src\Protocol.cs', 'src\Joysticks.cs', 'src\VJoy.cs', 'src\Network.cs', 'src\AudioDevices.cs', 'src\AudioLink.cs', 'tests\SelfTest.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
& $csc /nologo /codepage:65001 /platform:x64 "/out:$out" $files
if ($LASTEXITCODE -ne 0) { throw "A compilação do teste falhou." }
& $out
exit $LASTEXITCODE
