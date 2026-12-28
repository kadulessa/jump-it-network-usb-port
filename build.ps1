# Gera dist\JumpITUSB.exe (app) e dist\JumpITUSB-Setup.exe (instalador)
# com o compilador C# que já vem no Windows.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$dist = Join-Path $root 'dist'
$assets = Join-Path $root 'assets'
New-Item -ItemType Directory -Force $dist | Out-Null

$common = '/nologo', '/codepage:65001', '/target:winexe', '/platform:x64', '/optimize+', '/warn:4',
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

# Ícone: desenhado com o mesmo logotipo da interface.
$icon = Join-Path $assets 'app.ico'
if (-not (Test-Path $icon)) {
    Add-Type -AssemblyName System.Drawing, System.Windows.Forms
    Add-Type -Path (Join-Path $root 'src\Theme.cs') -ReferencedAssemblies System.Drawing, System.Windows.Forms
    $images = foreach ($size in 16, 32, 48, 256) {
        $bmp = New-Object System.Drawing.Bitmap $size, $size
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        [JumpIT.Theme]::Logo($g, (New-Object System.Drawing.Rectangle 0, 0, ($size - 1), ($size - 1)))
        $g.Dispose()
        $png = New-Object System.IO.MemoryStream
        $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , @($size, $png.ToArray())
    }
    $out = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($icon))
    $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($i in $images) {
        $out.Write([byte]($i[0] % 256)); $out.Write([byte]($i[0] % 256)); $out.Write([byte]0); $out.Write([byte]0)
        $out.Write([uint16]1); $out.Write([uint16]32)
        $out.Write([uint32]$i[1].Length); $out.Write([uint32]$offset)
        $offset += $i[1].Length
    }
    foreach ($i in $images) { $out.Write([byte[]]$i[1]) }
    $out.Close()
}

$app = Join-Path $dist 'JumpITUSB.exe'
& $csc $common "/out:$app" "/win32icon:$icon" "/win32manifest:$assets\app.manifest" $src
if ($LASTEXITCODE -ne 0) { throw "A compilação do app falhou." }

# vJoy oficial (licença MIT), embutido no instalador. A versão é fixada pelo hash.
$vendor = Join-Path $root 'vendor'
$vjoy = Join-Path $vendor 'vJoySetup_v2.2.2.0_Win10_Win11.exe'
if (-not (Test-Path $vjoy)) {
    New-Item -ItemType Directory -Force $vendor | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest 'https://github.com/BrunnerInnovation/vJoy/releases/download/v2.2.2.0/vJoySetup_v2.2.2.0_Win10_Win11.exe' -OutFile $vjoy -UseBasicParsing
}
if ((Get-FileHash $vjoy).Hash -ne 'EF569A3105CD301B89580F18F60C66B339E95296ACF2C0DFCAF4B4BBF8AB68FE') {
    throw "O instalador do vJoy em vendor\ não é o esperado. Apague o arquivo e compile de novo."
}

# O instalador carrega o app dentro dele e pede permissão de administrador.
$adminManifest = Join-Path $dist 'setup.manifest'
(Get-Content "$assets\app.manifest" -Raw -Encoding UTF8).Replace('asInvoker', 'requireAdministrator') |
    Set-Content $adminManifest -Encoding UTF8
$setup = Join-Path $dist 'JumpITUSB-Setup.exe'
& $csc $common "/out:$setup" "/win32icon:$icon" "/win32manifest:$adminManifest" /r:System.Management.dll "/resource:$app,JumpITUSB.exe" "/resource:$vjoy,vJoySetup.exe" `
    "/resource:$vendor\vJoy-LICENSE.txt,vJoy-LICENSE.txt" `
    (Join-Path $root 'installer\Setup.cs') (Join-Path $root 'src\Theme.cs') `
    (Join-Path $root 'src\Protocol.cs') (Join-Path $root 'src\VJoy.cs')
if ($LASTEXITCODE -ne 0) { throw "A compilação do instalador falhou." }
Remove-Item $adminManifest

Write-Host "Gerado: $app"
Write-Host "Gerado: $setup"
