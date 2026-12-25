<#
Se ejecuta DENTRO de Windows Sandbox (lo lanza run.ps1). Extrae el ZIP, abre la aplicación, descarga tres
publicaciones públicas manejando la ventana y anota en result.txt qué ha ido bien.
Fuera del Sandbox solo sirve para ensayarlo: hay que dar -Destino y -Navegadores para no tocar lo del usuario.
#>
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$Resultados, [string]$Trabajo = 'C:\prueba', [string]$Destino, [string]$Navegadores)
$ErrorActionPreference = 'Stop'
$enSandbox = $env:USERNAME -eq 'WDAGUtilityAccount'
if (-not $enSandbox -and -not ($Destino -and $Navegadores)) { throw 'Fuera de Windows Sandbox hacen falta -Destino y -Navegadores.' }
$informe = Join-Path $Resultados 'result.txt'
[IO.File]::WriteAllText($informe, '', (New-Object Text.UTF8Encoding $true))
function Write-Informe([string]$t) { [IO.File]::AppendAllText($informe, "$t`r`n"); Write-Host $t }
function Test-Punto([string]$que, [bool]$bien, [string]$dato) { Write-Informe ("{0}  {1}{2}" -f $(if ($bien) { 'BIEN' } else { 'MAL ' }), $que, $(if ($dato) { ": $dato" })) }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class Ventana {
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  struct R { public int a, b, c, d; }
  public static void Foto(IntPtr h, string f) { R r; GetWindowRect(h, out r); using (var b = new Bitmap(r.c - r.a, r.d - r.b)) { using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); } b.Save(f); } }
}
'@
$AE = [Windows.Automation.AutomationElement]; $dentro = [Windows.Automation.TreeScope]::Descendants; $tipos = [Windows.Automation.ControlType]
function Get-Elementos($tipo) { $script:w.FindAll($dentro, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $tipo))) | Where-Object { -not $_.Current.IsOffscreen } }
function Get-Textos { (Get-Elementos $tipos::Text | ForEach-Object { $_.Current.Name }) -join ' | ' }
function Wait-Que([scriptblock]$listo, [int]$segundos) { $r = [Diagnostics.Stopwatch]::StartNew(); while ($r.Elapsed.TotalSeconds -lt $segundos) { $x = & $listo; if ($x) { return $x }; Start-Sleep -Milliseconds 400 } }
function Get-Boton([string]$nombre) { Get-Elementos $tipos::Button | Where-Object { $_.Current.Name -like $nombre -and $_.Current.IsEnabled } | Select-Object -First 1 }
function Save-Pantalla([string]$nombre) {
    $z = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $foto = New-Object Drawing.Bitmap $z.Width, $z.Height
    [Drawing.Graphics]::FromImage($foto).CopyFromScreen($z.Location, [Drawing.Point]::Empty, $z.Size)
    $foto.Save("$Resultados\$nombre")
}
function Invoke-Boton($b) { $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }

try {
    # ---------- Qué hay en este Windows ----------
    $so = Get-CimInstance Win32_OperatingSystem
    Write-Informe "$($so.Caption) $($so.Version), en $(if ($enSandbox) { 'Windows Sandbox' } else { 'un equipo normal (ensayo)' })"
    $dotnet = (Test-Path "$env:ProgramFiles\dotnet") -or [bool](Get-Command dotnet -ErrorAction SilentlyContinue)
    $vc = @('vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll' | Where-Object { Test-Path "$env:SystemRoot\System32\$_" })
    Test-Punto 'No hay .NET moderno instalado' (-not $dotnet)
    Write-Informe "      Piezas de Visual C++ en Windows: $(if ($vc) { $vc -join ', ' } else { 'ninguna' })"

    # ---------- Extraer y abrir ----------
    $carpeta = (New-Item -ItemType Directory -Force (Join-Path $Trabajo "Mis cosas ñ áé (prueba)")).FullName
    Copy-Item $Zip "$Trabajo\app.zip"
    $s = New-Object -ComObject Shell.Application
    $s.NameSpace($carpeta).CopyHere($s.NameSpace("$Trabajo\app.zip").Items(), 0x614)
    $app = Join-Path $carpeta 'Media Drop Downloader'
    $hay = @(Get-ChildItem $app -Recurse -File).Count
    Test-Punto 'Se extrae con el Explorador' ($hay -ge 18) "$hay archivos"

    foreach ($m in 'yt-dlp', 'gallery-dl', 'deno') {
        $v = @(& "$app\bin\$m.exe" --version)[0] # Entero: cortar la salida cambia el código de fin.
        Test-Punto "$m arranca" ($LASTEXITCODE -eq 0) "$v"
    }
    $v = @(& "$app\bin\ffmpeg.exe" -version)[0]
    Test-Punto 'FFmpeg arranca' ($LASTEXITCODE -eq 0) ("$v" -replace ' Copyright.*')

    $tempAntes = @(Get-ChildItem $env:TEMP -Force | ForEach-Object Name)
    $i = New-Object Diagnostics.ProcessStartInfo "$app\MediaDropDownloader.exe"
    $i.UseShellExecute = $false
    # En inglés, porque los botones se buscan por su nombre.
    $i.Arguments = '--idioma en'
    if ($Destino) { $i.Arguments += " --destino `"$Destino`" --navegadores `"$Navegadores`"" }
    $reloj = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($i)
    [void](Wait-Que { $p.Refresh(); $p.HasExited -or $p.MainWindowHandle -ne [IntPtr]::Zero } 60)
    if ($p.HasExited) { throw "La aplicación se ha cerrado al abrirla, con el código $($p.ExitCode)" }
    Test-Punto 'La ventana se abre' ($p.MainWindowHandle -ne [IntPtr]::Zero) "$([math]::Round($reloj.Elapsed.TotalSeconds, 1)) s"
    $script:w = $AE::FromHandle($p.MainWindowHandle)
    $ajenos = @($p.Modules | ForEach-Object FileName | Where-Object { $_ -notlike "$env:SystemRoot\*" -and -not $_.StartsWith($app) })
    Test-Punto 'Solo carga lo suyo y lo de Windows' ($ajenos.Count -eq 0) ($ajenos -join ', ')

    # ---------- Descargar ----------
    Start-Sleep 1
    $caja = Get-Elementos $tipos::Edit | Select-Object -First 1
    $caja.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue("https://www.youtube.com/watch?v=jNQXAC9IVRw`r`nhttps://www.instagram.com/p/BoHk1haB5tM/`r`nhttps://x.com/perrypumas/status/894001459754180609")
    $buscar = Wait-Que { Get-Boton 'Search' } 10
    # El otro botón, «Paste and search», leería el portapapeles.
    if (-not $buscar) { throw 'No aparece el botón «Search»' }
    Invoke-Boton $buscar
    $b = Wait-Que { Get-Boton 'Download all 3' } 90
    [Ventana]::Foto($p.MainWindowHandle, "$Resultados\1-search.png")
    Test-Punto 'Encuentra las tres publicaciones' ([bool]$b) $(if (-not $b) { Get-Textos })
    if (-not $b) { $b = Get-Boton 'Download*' }
    if ($b) {
        Invoke-Boton $b
        [void](Wait-Que { ([regex]::Matches((Get-Textos), 'Saved, ')).Count -ge 3 } 90)
    }
    [Ventana]::Foto($p.MainWindowHandle, "$Resultados\2-downloads.png")
    Write-Informe "      Cola: $((Get-Textos) -replace '^.*?In the queue \| ')"
    $donde = if ($Destino) { $Destino } else { "$app\downloads" }
    $bajados = @(Get-ChildItem $donde -Recurse -File -ErrorAction SilentlyContinue)
    foreach ($r in @{ Red = 'YouTube'; N = 1 }, @{ Red = 'Instagram'; N = 5 }, @{ Red = 'X'; N = 4 }) {
        $n = @($bajados | Where-Object { $_.Directory.Name -eq $r.Red -and $_.Length -gt 10KB }).Count
        Test-Punto "Descarga de $($r.Red)" ($n -eq $r.N) "$n de $($r.N) archivos en $donde\$($r.Red)"
    }
    $video = $bajados | Where-Object Extension -eq '.mp4' | Select-Object -First 1
    if ($video) {
        $ErrorActionPreference = 'Continue'
        $e = & "$app\bin\ffmpeg.exe" -v error -xerror -nostdin -i $video.FullName -f null - 2>&1
        Test-Punto 'El vídeo se lee entero sin errores' ($LASTEXITCODE -eq 0) "$e"
        $ErrorActionPreference = 'Stop'
    }

    # ---------- Cerrar ----------
    [void]$p.CloseMainWindow()
    Test-Punto 'Se cierra bien' ($p.WaitForExit(15000))
    $nuevos = @(Get-ChildItem $env:TEMP -Force | ForEach-Object Name | Where-Object { $_ -notin $tempAntes -and $_ -match '_MEI|\.net|MediaDrop|yt-dlp|deno' })
    Test-Punto 'No deja restos en TEMP' ($nuevos.Count -eq 0) ($nuevos -join ', ')
    Test-Punto 'No deja restos en data\tmp' (@(Get-ChildItem "$app\data\tmp" -Force).Count -eq 0)

    # ---------- En árabe ----------
    # La ventana va al revés, y eso solo se ve bien fotografiando la pantalla: PrintWindow la devuelve reflejada.
    if ($enSandbox) {
        $i.Arguments = '--idioma ar'
        $p = [Diagnostics.Process]::Start($i)
        [void](Wait-Que { $p.Refresh(); $p.HasExited -or $p.MainWindowHandle -ne [IntPtr]::Zero } 60)
        Start-Sleep 3
        Save-Pantalla '4-arabic.png'
        [void]$p.CloseMainWindow()
        Test-Punto 'Se abre y se cierra en árabe' ($p.WaitForExit(15000))
    }

    # ---------- El aviso de Windows ----------
    # Solo aquí dentro: abre un cuadro en la pantalla y nadie lo contesta.
    if ($enSandbox) {
        Set-Content "$app\MediaDropDownloader.exe" -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
        $a = [Diagnostics.Stopwatch]::StartNew()
        $orden = Start-Job { param($x) Start-Process $x } -ArgumentList "$app\MediaDropDownloader.exe"
        $abierta = Wait-Que { Get-Process MediaDropDownloader -ErrorAction SilentlyContinue } 15
        Write-Informe "      Descargado de internet y abierto como con doble clic: $(if ($abierta) { "se abre solo en $([math]::Round($a.Elapsed.TotalSeconds, 1)) s" } else { 'Windows lo para y espera respuesta (ver 3-warning.png)' })"
        Save-Pantalla '3-warning.png'
    }
}
catch { Write-Informe "MAL   La prueba se ha parado: $_ (línea $($_.InvocationInfo.ScriptLineNumber))" }
finally {
    if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue }
    Write-Informe 'FIN'
    # Apagar el Sandbox lo cierra y borra todo lo que hay dentro.
    if ($enSandbox) { Start-Sleep 2; shutdown.exe /s /t 3 }
}
