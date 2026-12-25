# Bajatodo

App portable de Windows (C#, WPF, .NET 10, win-x64) para descargar vídeo, audio y
fotos de muchas redes. Usa yt-dlp, gallery-dl, FFmpeg y Deno como programas
externos.

- `ESPECIFICACION.txt`: qué hay que construir. Léela antes de tocar nada.
- `diseno/`: imágenes de referencia y `.dc.html` con medidas y colores exactos.
- `referencia/Descargador.cs`: versión anterior. Se consulta, no se usa de base.

## Reglas de trabajo

- Lo marcado [ACORDADO] no se cambia sin preguntar. Lo marcado [PROPUESTA] se puede
  mejorar explicando el motivo.
- Se trabaja por fases, en el orden del apartado 11. Al acabar cada una: enseñar qué
  funciona y qué no, y esperar el visto bueno antes de seguir.
- El apartado 8 (lecciones) y el 4 (privacidad) se cumplen desde el principio.
- Compilar y ejecutar en este Windows. No dar nada por hecho sin probarlo, y decir
  claramente lo que no se haya podido probar.
- Comprobar en la documentación actual las opciones de yt-dlp y gallery-dl.
- Hablar en español y explicar los términos técnicos.
- Hechas la 0 (motores), la 1 (núcleo), la 2 (pantalla Descargar y cola), la 3 (Historial y Ajustes), la 4
  (sesión de Firefox y cookies), la 5 (listas, perfiles, historias y directos) y la 6 (ZIP portable). La 1.1 añade
  otros navegadores, borrar, colecciones, temas y nombres a medida.

## Núcleo (`src/Bajatodo.Nucleo`)

- `Motores.Buscar(enlace)` → `Busqueda`; `Motores.Preparar(busqueda, opciones, destino)` →
  `DescargaActiva`. `Continuar` descarga; cancelar su testigo es PAUSAR; `Dispose` es CANCELAR.
- `redes.json` decide el motor por dominio y forma del enlace. `Argumentos.cs` es el único sitio
  donde se escriben opciones de yt-dlp y gallery-dl para analizar y descargar.
- `Fallos.Explicar` da qué ha pasado, qué hacer y qué botón ofrecer.
- `PruebasLecciones.cs` tiene una prueba por cada lección (L1 a L8). Usa `MotorFalso` con el
  nombre de los motores; el enlace `https://falso.test/<caso>` decide qué ocurre.

## Comandos

Los motores van en `motores/bin` (no se suben al repositorio).

```powershell
dotnet build
dotnet test pruebas/Bajatodo.Pruebas                               # motor simulado, sin red
dotnet run --project src/Bajatodo.Consola -- analizar "<enlace>"   # redes reales, sin sesión
dotnet run --project src/Bajatodo.Consola -- descargar "<enlace>" [carpeta]
dotnet run --project src/Bajatodo.Consola -- probar <lista.txt> [carpeta]
dotnet run --project src/Bajatodo -- --destino C:\pruebas          # la ventana, sin tocar Descargas
dotnet run --project src/Bajatodo -- --datos C:\pruebas\datos      # con otros ajustes e historial
dotnet run --project src/Bajatodo -- --navegadores C:\pruebas\nav # sin mirar los de verdad
powershell -ExecutionPolicy Bypass -File publicar.ps1              # pruebas y ZIP, en publicado/
```

## Paquete portable

- Los guiones solo borran dentro de `artifacts/`. En `publicado/` no: ahí la persona guarda y abre cosas suyas.
- `publicar.ps1` crea `publicado/Bajatodo-<versión>-win-x64.zip` y su `.sha256`. La versión está en
  `Directory.Build.props`. Los textos del paquete están en `portable/`. El `.ps1` va en UTF-8 con BOM: PowerShell 5.1
  estropea las tildes sin él.
- Un solo `.exe` con .NET dentro y cinco `.dll` de WPF al lado. No meterlas dentro: Windows las extraería en TEMP.
- `Programa.Main` comprueba que esté todo antes de tocar WPF: abierto desde dentro del ZIP, WPF se cierra sin avisar.
- `pruebas/limpio/probar.ps1` prueba el ZIP en Windows Sandbox y deja informe e imágenes en `artifacts/limpio/resultados`.
  `dentro.ps1` es lo que se ejecuta allí. Tarda unos dos minutos y pasa entera (25-12-2026).
- Para probar el ZIP: arrancarlo con `UseShellExecute = false`. Con la marca de internet y desde el Explorador sale SmartScreen.

- Público en https://github.com/Sergi392UA/Bajatodo, con licencia GPL 3. Los commits de allí llevan el correo anónimo de
  GitHub: no subir ninguno con el correo personal. El ZIP va en «Releases», no en el repositorio.

Resultados por red: `docs/compatibilidad.md`.

## Ventana (`src/Bajatodo`)

- `ModeloDescargar` (pantalla), `Ficha` (un enlace) y `TarjetaCola` (una descarga) no dependen de la
  ventana y tienen pruebas. `Cola` está en el núcleo: dos a la vez, avisa desde cualquier hilo.
- Colores y plantillas en `Estilos.xaml`. Todo control nuevo necesita nombre accesible y foco visible:
  `PruebasTeclado` recorre la pantalla con el tabulador y falla si no.
- `Servicios` es lo que comparten las tres pantallas: motores, ajustes, historial, registro y actualizador.
  `ModeloPrincipal` las une. Los ajustes se cambian siempre con `Servicios.Cambiar`, que guarda y avisa.
- Colores: `Temas/Oscuro.xaml` y `Temas/Claro.xaml`, con las mismas claves (lo comprueba una prueba). Usarlos
  con `DynamicResource`; con `StaticResource` no cambian al elegir otro aspecto.
- Los demás temas salen de esos dos cambiando el tono (`Tema.Colores`). `PruebasTeclado` comprueba el contraste de todos.
- No poner `Padding` a un `ScrollViewer`: recorta el marco del foco. Va como `Margin` del contenido (hay prueba).
- `Dialogo` pregunta o pide un nombre con los colores de la app. Los modelos lo usan por `Confirmar` y `PedirNombre`.
- No crear `App` en las pruebas: ejecuta el arranque y abre otra ventana.
- La letra se toma de `src/Bajatodo/Fuentes/*.ttf`; si no está, se usa Segoe UI.

## Listas y directos

- `Analisis.Contenido` son los `Elemento` de una página de 30 (`LectorListas`). `Motores.Pagina` pide la siguiente.
  La pantalla es `ModeloLista` + `PantallaLista`, que ocupa el sitio de Descargar.
- Lo elegido entra en la cola como `SinAbrir` y se busca al llegarle el turno, con una pausa por red (`FrenoRedes.Turno`).
  Lo que no tiene enlace propio se baja junto, por posiciones (`Analisis.Solo`).
- Con un 429, la cola deja en pausa el resto de esa red.
- `DescargaActiva.Grabar`: parar mata el motor y FFmpeg rehace el MP4. «Desde ahora» se graba en MPEG-TS, que aguanta
  el corte; `QuitarUltimoFotograma` quita el que queda a medias. Un directo no se pausa ni ocupa turno.
- Rangos: `-I 1:30` en yt-dlp incluye el 30; en gallery-dl `--post-range 1:30` no: escribir `1-30`.
- En las pruebas de ventana, no pulsar «Pegar y buscar»: lee el portapapeles de quien las ejecuta.

## Sesión

- Orden fijo en `Ficha.Buscar`: primero sin sesión; con ella solo si la red la exige y el usuario acepta o marcó
  «siempre». `Busqueda.Sesion` lleva la misma a la descarga. `TarjetaCola` hace lo mismo si la piden al descargar.
- Apagada de fábrica (`Ajustes.SesionNavegador`). `Navegadores.Instalados` da los que hay; con `--navegadores`, cada uno está
  en una subcarpeta con su id (`firefox`, `brave`, `edge`...).
- Chromium: `v10` se puede leer, `v20` está atado al navegador (`EstadoSesion.Protegida`): no saltárselo. Con el navegador
  abierto el archivo está bloqueado (`EnUso`).
- `Sesiones` dice si existe la cookie de sesión (`sesion` en `redes.json`), sin pedir nunca la columna `value`.
- `Sesion.Argumentos` da al motor una copia temporal con solo las cookies de esa red. Los motores no leen
  `cookies.sqlite-wal`, donde Firefox abierto guarda lo último: no pasarles nunca el perfil original.
- En `ajustes.json` solo van la ruta del archivo de cookies y los nombres de las redes con «siempre».
- Las pruebas usan perfiles inventados (`BancoDePruebas.Firefox`). No leer el Firefox de quien las ejecuta.

## Datos (`datos/`)

- `ajustes.json` se escribe en otro archivo y se cambia de golpe. `historial.db` usa el SQLite de Windows
  (`winsqlite3.dll`, en `Sqlite.cs`), sin bibliotecas añadidas. Si uno está estropeado se aparta, no se borra.
- `Plantilla` monta el nombre de archivo con texto y datos. Las colecciones están en `historial.db` y no mueven archivos.
- Borrar manda a la Papelera solo lo apuntado en el historial, y lo que siga en disco no se quita de la lista.
- Sin otra carpeta elegida, se guarda en `downloads`, junto al programa.
- `RutaGuardada` guarda la ruta completa y la relativa al programa, para el USB y para mover la carpeta.
- `Actualizador`: solo sitios oficiales, SHA-256 obligatorio, prueba el programa nuevo antes de ponerlo y deja el
  anterior en `bin/anterior`. Una vez al día se pregunta si hay versiones nuevas; nunca se instalan solas.
- Al cerrar, `ModeloPrincipal.Cerrar` para los motores y espera: así no quedan restos en `datos/tmp`.

## Comprobado en la documentación y el código de los motores (25-12-2026)

- gallery-dl publica sus `.exe` y `SHA256SUMS` en Codeberg; en GitHub ya no hay `.exe`.
- `yt-dlp --cookies ARCHIVO` también ESCRIBE en ese archivo. Pasarle siempre una copia
  temporal, nunca el original del usuario.
- Con `--cookies-from-browser firefox`, yt-dlp copia la base de cookies entera a TEMP
  (gallery-dl solo si no puede abrirla directamente). Si se mata el proceso, la copia
  se queda: usar una carpeta TEMP por proceso, borrarla siempre al terminar y limpiar
  `datos/tmp` al arrancar.
- gallery-dl guarda sesiones y cookies en `%APPDATA%/gallery-dl/cache.sqlite3`, fuera de
  la carpeta portable. Desactivado con `-o cache.file=:memory:` (probado).
- La salida de `yt-dlp -J` puede llevar cookies. No guardarla en el registro ni en el
  historial sin limpiarla.
- `--embed-subs` solo funciona con mp4, webm y mkv. MOV no admite VP9 al copiar. Por eso el MOV se
  baja como MKV y lo crea FFmpeg (`DescargaActiva.CrearMov`).
- `--live-from-start` es experimental y solo vale en unas pocas webs (YouTube, Twitch...).
- `gallery-dl.exe` lleva dentro yt-dlp y las DLL de Visual C++. Probado en un Windows sin ellas.
- Reddit bloquea a yt-dlp y gallery-dl sin sesión. Se usa `LectorReddit.cs`, que lee la página
  pública para incrustar. Si Reddit la cierra, decir que pide sesión: no esquivar el bloqueo.
