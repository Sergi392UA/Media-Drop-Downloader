<#
Genera el ZIP portable en la carpeta «publicado».

  powershell -ExecutionPolicy Bypass -File publicar.ps1               pasa las pruebas y crea el ZIP
  powershell -ExecutionPolicy Bypass -File publicar.ps1 -SinPruebas   solo crea el ZIP

Necesita el SDK de .NET 10 y los cinco motores en motores\bin.
#>
param([switch]$SinPruebas)
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
$salida = Join-Path $raiz 'publicado'
# Se monta en «artifacts», que es solo de los guiones: en «publicado» puede haber cosas de quien lo usa.
$carpeta = Join-Path $raiz 'artifacts\paquete\Bajatodo'
[void](New-Item -ItemType Directory -Force $salida)
$bin = Join-Path $raiz 'motores\bin'

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "Ha fallado: dotnet $args" }
}

# ---------- Comprobar los motores ----------
$motores = @(
    @{ Nombre = 'yt-dlp';     Archivos = @('yt-dlp.exe');                Pedir = '--version'; Licencia = 'Unlicense; el .exe, GPL 3 (licencias\GPL-3.0.txt)'; Codigo = 'https://github.com/yt-dlp/yt-dlp' }
    @{ Nombre = 'gallery-dl'; Archivos = @('gallery-dl.exe');            Pedir = '--version'; Licencia = 'GPL 2 (licencias\GPL-2.0.txt)'; Codigo = 'https://codeberg.org/mikf/gallery-dl' }
    @{ Nombre = 'FFmpeg';     Archivos = @('ffmpeg.exe', 'ffprobe.exe'); Pedir = '-version';  Licencia = 'GPL 3 (licencias\GPL-3.0.txt)'; Codigo = "https://github.com/FFmpeg/FFmpeg`r`n    https://www.gyan.dev/ffmpeg/builds" }
    @{ Nombre = 'Deno';       Archivos = @('deno.exe');                  Pedir = '--version'; Licencia = 'MIT'; Codigo = 'https://github.com/denoland/deno' }
)
$lista = foreach ($m in $motores) {
    foreach ($a in $m.Archivos) { if (-not (Test-Path (Join-Path $bin $a))) { throw "Falta $a en $bin" } }
    $texto = (& (Join-Path $bin $m.Archivos[0]) $m.Pedir | Out-String)
    if ($LASTEXITCODE -ne 0 -or $texto -notmatch '\d+(\.\d+)+') { throw "$($m.Nombre) no arranca" }
    "  {0,-24} licencia {1}`r`n    {2}" -f "$($m.Nombre) $($Matches[0])", $m.Licencia, $m.Codigo
}

# ---------- Pruebas y compilación ----------
if (-not $SinPruebas) { Invoke-Dotnet test (Join-Path $raiz 'pruebas\Bajatodo.Pruebas') -c Release --nologo }

# Solo se borra lo que crea este mismo script.
if (Test-Path $carpeta) { Remove-Item $carpeta -Recurse -Force }
# Los .dll de WPF van al lado del .exe. Metidos dentro, Windows los extraería en la carpeta TEMP del equipo.
Invoke-Dotnet publish (Join-Path $raiz 'src\Bajatodo') -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o $carpeta --nologo

# ---------- Lo demás ----------
$nuevoBin = (New-Item -ItemType Directory (Join-Path $carpeta 'bin')).FullName
foreach ($a in $motores.Archivos) { Copy-Item (Join-Path $bin $a) $nuevoBin }
Copy-Item (Join-Path $raiz 'portable\licencias') $carpeta -Recurse
$licencias = Join-Path $carpeta 'licencias'
Copy-Item (Join-Path $raiz 'src\Bajatodo\Fuentes\OFL.txt') $licencias
$net = Split-Path (Get-Command dotnet).Source
Copy-Item (Join-Path $net 'LICENSE.txt') (Join-Path $licencias 'NET.txt')
Copy-Item (Join-Path $net 'ThirdPartyNotices.txt') (Join-Path $licencias 'NET-terceros.txt')

$version = (Get-Item (Join-Path $carpeta 'Bajatodo.exe')).VersionInfo.ProductVersion -replace '\+.*'
$leeme = [IO.File]::ReadAllText((Join-Path $raiz 'portable\LEEME.txt')).Replace('{VERSION}', $version).Replace('{MOTORES}', ($lista -join "`r`n"))
# Con la marca de UTF-8 y los saltos de Windows, el Bloc de notas antiguo también lo lee bien.
[IO.File]::WriteAllText((Join-Path $carpeta 'LEEME.txt'), ($leeme -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $true))

# ---------- ZIP ----------
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $salida "Bajatodo-$version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in Get-ChildItem $carpeta -Recurse -File) {
        # A mano y no con Compress-Archive, que escribe las rutas con «\» y algunos programas no las entienden.
        $nombre = 'Bajatodo/' + $f.FullName.Substring($carpeta.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, $nombre, 'Optimal')
    }
} finally { $z.Dispose() }
$suma = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$zip.sha256", "$suma *$(Split-Path $zip -Leaf)`n")

$mb = { param($x) '{0:N0} MB' -f ($x / 1MB) }
"`nListo: $zip"
"ZIP: $(& $mb (Get-Item $zip).Length). Extraído: $(& $mb (Get-ChildItem $carpeta -Recurse -File | Measure-Object Length -Sum).Sum)"
"SHA-256: $suma"
