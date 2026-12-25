<#
Prueba el último ZIP de «releases» en Windows Sandbox: un Windows vacío que se borra al cerrarlo.

  powershell -ExecutionPolicy Bypass -File tests\clean\run.ps1

Al Sandbox solo se le enseñan dos carpetas: una con el ZIP y el guion, de solo lectura, y otra para los resultados.
#>
$ErrorActionPreference = 'Stop'
if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe")) { throw 'Windows Sandbox no está activado, o falta reiniciar.' }
$salida = Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'releases'
$limpia = Join-Path (Split-Path $salida) 'artifacts\clean' # Solo de este guion: se vacía cada vez.
$zip = Get-ChildItem $salida -Filter 'Media-Drop-Downloader-*-win-x64.zip' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $zip) { throw 'No hay ningún ZIP en «releases». Ejecuta antes publish.ps1.' }

$entrada = (New-Item -ItemType Directory -Force (Join-Path $limpia 'input')).FullName
$resultados = (New-Item -ItemType Directory -Force (Join-Path $limpia 'results')).FullName
Get-ChildItem $entrada, $resultados -File | Remove-Item
Copy-Item $zip.FullName (Join-Path $entrada 'app.zip')
Copy-Item (Join-Path $PSScriptRoot 'inside.ps1') $entrada

$x = { param($t) [Security.SecurityElement]::Escape($t) }
$wsb = Join-Path $limpia 'test.wsb'
[IO.File]::WriteAllText($wsb, @"
<Configuration>
  <Networking>Enable</Networking>
  <VGpu>Disable</VGpu>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MemoryInMB>4096</MemoryInMB>
  <MappedFolders>
    <MappedFolder><HostFolder>$(& $x $entrada)</HostFolder><SandboxFolder>C:\input</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(& $x $resultados)</HostFolder><SandboxFolder>C:\results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell.exe -ExecutionPolicy Bypass -Command "Start-Process powershell.exe '-ExecutionPolicy Bypass -File C:\input\inside.ps1 -Zip C:\input\app.zip -Resultados C:\results'"</Command></LogonCommand>
</Configuration>
"@)
Start-Process $wsb
'Windows Sandbox se está abriendo. No toques su ventana: se cierra sola al terminar, en unos minutos.'
$informe = Join-Path $resultados 'result.txt'
$limite = (Get-Date).AddMinutes(9)
while ((Get-Date) -lt $limite) {
    if ((Test-Path $informe) -and (Get-Content $informe -Encoding UTF8 -Tail 1) -eq 'FIN') { Get-Content $informe -Encoding UTF8; "Imágenes: $resultados"; return }
    Start-Sleep 2
}
if (Test-Path $informe) { Get-Content $informe -Encoding UTF8 }
throw 'La prueba no ha terminado en 9 minutos.'
