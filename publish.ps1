<#
Genera en «releases» los dos ZIP de una versión: el completo y el que usa la aplicación para actualizarse, sin los motores.

  powershell -ExecutionPolicy Bypass -File publish.ps1               pasa las pruebas y crea el ZIP
  powershell -ExecutionPolicy Bypass -File publish.ps1 -SinPruebas   solo crea el ZIP

Necesita el SDK de .NET 10 y los cinco motores en engines\bin.

El de actualizar se firma con la clave privada de «-Clave», que está fuera del repositorio. Sin ella se crea solo el completo.
Las novedades que enseña la aplicación están en portable\news.json. En GitHub hay que subir los cinco archivos.
#>
param([switch]$SinPruebas, [string]$Clave = (Join-Path $env:USERPROFILE '.media-drop-downloader\update-private-key.pem'))
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
$salida = Join-Path $raiz 'releases'
# Se monta en «artifacts», que es solo de los guiones: en «releases» puede haber cosas de quien lo usa.
$carpeta = Join-Path $raiz 'artifacts\package\Media Drop Downloader'
[void](New-Item -ItemType Directory -Force $salida)
$bin = Join-Path $raiz 'engines\bin'

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "Ha fallado: dotnet $args" }
}

# ---------- Comprobar los motores ----------
$motores = @(
    @{ Nombre = 'yt-dlp';     Archivos = @('yt-dlp.exe');                Pedir = '--version'; Licencia = 'Unlicense; .exe: GPL 3 (licenses\GPL-3.0.txt)'; Codigo = 'https://github.com/yt-dlp/yt-dlp' }
    @{ Nombre = 'gallery-dl'; Archivos = @('gallery-dl.exe');            Pedir = '--version'; Licencia = 'GPL 2 (licenses\GPL-2.0.txt)'; Codigo = 'https://codeberg.org/mikf/gallery-dl' }
    @{ Nombre = 'FFmpeg';     Archivos = @('ffmpeg.exe', 'ffprobe.exe'); Pedir = '-version';  Licencia = 'GPL 3 (licenses\GPL-3.0.txt)'; Codigo = "https://github.com/FFmpeg/FFmpeg`r`n    https://www.gyan.dev/ffmpeg/builds" }
    @{ Nombre = 'Deno';       Archivos = @('deno.exe');                  Pedir = '--version'; Licencia = 'MIT'; Codigo = 'https://github.com/denoland/deno' }
)
$lista = foreach ($m in $motores) {
    foreach ($a in $m.Archivos) { if (-not (Test-Path (Join-Path $bin $a))) { throw "Falta $a en $bin" } }
    $texto = (& (Join-Path $bin $m.Archivos[0]) $m.Pedir | Out-String)
    if ($LASTEXITCODE -ne 0 -or $texto -notmatch '\d+(\.\d+)+') { throw "$($m.Nombre) no arranca" }
    "  {0,-24} {1}`r`n    {2}" -f "$($m.Nombre) $($Matches[0])", $m.Licencia, $m.Codigo
}

# ---------- Pruebas y compilación ----------
if (-not $SinPruebas) { Invoke-Dotnet test (Join-Path $raiz 'tests\MediaDropDownloader.Tests') -c Release --nologo }

# Solo se borra lo que crea este mismo script.
if (Test-Path $carpeta) { Remove-Item $carpeta -Recurse -Force }
# Los .dll de WPF van al lado del .exe. Metidos dentro, Windows los extraería en la carpeta TEMP del equipo.
Invoke-Dotnet publish (Join-Path $raiz 'src\MediaDropDownloader') -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o $carpeta --nologo

# ---------- Lo demás ----------
$nuevoBin = (New-Item -ItemType Directory (Join-Path $carpeta 'bin')).FullName
foreach ($a in $motores.Archivos) { Copy-Item (Join-Path $bin $a) $nuevoBin }
Copy-Item (Join-Path $raiz 'portable\licenses') $carpeta -Recurse
$licencias = Join-Path $carpeta 'licenses'
Copy-Item (Join-Path $raiz 'src\MediaDropDownloader\Fonts\OFL.txt') $licencias
$net = Split-Path (Get-Command dotnet).Source
Copy-Item (Join-Path $net 'LICENSE.txt') (Join-Path $licencias 'NET.txt')
Copy-Item (Join-Path $net 'ThirdPartyNotices.txt') (Join-Path $licencias 'NET-ThirdParty.txt')

$version = (Get-Item (Join-Path $carpeta 'MediaDropDownloader.exe')).VersionInfo.ProductVersion -replace '\+.*'
foreach ($n in 'README.txt', 'LEEME.txt') {
    $leeme = [IO.File]::ReadAllText((Join-Path $raiz "portable\$n")).Replace('{VERSION}', $version).Replace('{MOTORES}', ($lista -join "`r`n"))
    # Con la marca de UTF-8 y los saltos de Windows, el Bloc de notas antiguo también lo lee bien.
    [IO.File]::WriteAllText((Join-Path $carpeta $n), ($leeme -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $true))
}

# ---------- ZIP ----------
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$mb = { param($x) '{0:N0} MB' -f ($x / 1MB) }
function New-Zip([string]$Nombre, $Archivos) {
    $zip = Join-Path $salida $Nombre
    foreach ($f in $zip, "$zip.sha256", "$zip.sig") { if (Test-Path $f) { Remove-Item $f } }
    $z = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($f in $Archivos) {
            # A mano y no con Compress-Archive, que escribe las rutas con «\» y algunos programas no las entienden.
            $dentro = 'Media Drop Downloader/' + $f.FullName.Substring($carpeta.Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, $dentro, 'Optimal')
        }
    } finally { $z.Dispose() }
    $suma = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
    [IO.File]::WriteAllText("$zip.sha256", "$suma *$Nombre`n")
    Write-Host "`nListo: $zip"
    Write-Host "ZIP: $(& $mb (Get-Item $zip).Length). Extraído: $(& $mb ($Archivos | Measure-Object Length -Sum).Sum)"
    Write-Host "SHA-256: $suma"
    $zip
}
$todos = Get-ChildItem $carpeta -Recurse -File
[void](New-Zip "Media-Drop-Downloader-$version-win-x64.zip" $todos)
if (-not (Test-Path $Clave)) { Write-Warning "Sin la clave privada ($Clave) no se crea el ZIP de actualizar: la aplicación no lo aceptaría."; return }
$app = New-Zip "Media-Drop-Downloader-$version-win-x64-app.zip" ($todos | Where-Object { -not $_.FullName.StartsWith("$nuevoBin\") })
Invoke-Dotnet run --project (Join-Path $raiz 'src\MediaDropDownloader.Console') -c Release -- firmar $app $Clave (Join-Path $raiz 'portable\news.json')
