# Media Drop Downloader

Se llamó Bajatodo hasta la 1.1. App portable de Windows (C#, WPF, .NET 10, win-x64) para descargar vídeo, audio y
fotos de muchas redes. Usa yt-dlp, gallery-dl, FFmpeg y Deno como programas
externos.

- `ESPECIFICACION.txt`: qué hay que construir. Léela antes de tocar nada.
- `design/`: imágenes de referencia y `.dc.html` con medidas y colores exactos.
- `reference/Descargador.cs`: versión anterior. Se consulta, no se usa de base.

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
  otros navegadores, borrar, colecciones, temas y nombres a medida. La 1.2, el nombre nuevo, el icono y diez idiomas.
- Carpetas, archivos y nombres de proyecto en inglés. El código, sus comentarios y los commits siguen en español.

## Núcleo (`src/MediaDropDownloader.Core`)

- `Motores.Buscar(enlace)` → `Busqueda`; `Motores.Preparar(busqueda, opciones, destino)` →
  `DescargaActiva`. `Continuar` descarga; cancelar su testigo es PAUSAR; `Dispose` es CANCELAR.
- `redes.json` decide el motor por dominio y forma del enlace. `Argumentos.cs` es el único sitio
  donde se escriben opciones de yt-dlp y gallery-dl para analizar y descargar.
- `Fallos.Explicar` da qué ha pasado, qué hacer y qué botón ofrecer.
- `PruebasLecciones.cs` tiene una prueba por cada lección (L1 a L8). Usa `FakeEngine` (tests/) con el
  nombre de los motores; el enlace `https://falso.test/<caso>` decide qué ocurre.

## Comandos

Los motores van en `engines/bin` (no se suben al repositorio).

```powershell
dotnet build
dotnet test tests/MediaDropDownloader.Tests                                                  # motor simulado, sin red
dotnet run --project src/MediaDropDownloader.Console -- analizar "<enlace>"                  # redes reales, sin sesión
dotnet run --project src/MediaDropDownloader.Console -- descargar "<enlace>" [carpeta]
dotnet run --project src/MediaDropDownloader.Console -- probar <lista.txt> [carpeta]
dotnet run --project src/MediaDropDownloader.Console -- spotify "<enlace>" [--cuantas 20]     # busca las canciones, no descarga
dotnet run --project src/MediaDropDownloader -- --destino C:\pruebas                         # la ventana, sin tocar Descargas
dotnet run --project src/MediaDropDownloader -- --datos C:\pruebas\datos                     # con otros ajustes e historial
dotnet run --project src/MediaDropDownloader -- --navegadores C:\pruebas\nav                 # sin mirar los de verdad
dotnet run --project src/MediaDropDownloader -- --idioma ar                                  # en un idioma, sin cambiar los ajustes
powershell -ExecutionPolicy Bypass -File publish.ps1                                         # pruebas y ZIP, en releases/
```

## Paquete portable

- Los guiones solo borran dentro de `artifacts/`. En `releases/` y `publicado/` (la de antes) no: ahí la persona guarda y abre cosas suyas.
- `publish.ps1` crea en `releases/` el ZIP completo y otro acabado en `-app.zip`, sin motores, con sus `.sha256` y la firma `.sig` del
  segundo. En GitHub se suben los cinco. Novedades en `portable/news.json`, en los diez idiomas. La versión está en
  `Directory.Build.props`. Los textos del paquete están en `portable/`. El `.ps1` va en UTF-8 con BOM: PowerShell 5.1
  estropea las tildes sin él.
- Un solo `.exe` con .NET dentro y cinco `.dll` de WPF al lado. No meterlas dentro: Windows las extraería en TEMP.
- `Programa.Main` comprueba que esté todo antes de tocar WPF: abierto desde dentro del ZIP, WPF se cierra sin avisar.
- `tests/clean/run.ps1` prueba el ZIP en Windows Sandbox y deja informe e imágenes en `artifacts/clean/results`.
  `inside.ps1` es lo que se ejecuta allí. Tarda unos dos minutos y pasa entera (25-12-2026).
- Para probar el ZIP: arrancarlo con `UseShellExecute = false`. Con la marca de internet y desde el Explorador sale SmartScreen.

- Público en https://github.com/Sergi392UA/Media-Drop-Downloader, con licencia GPL 3. Los commits de allí llevan el correo anónimo de
  GitHub: no subir ninguno con el correo personal. El ZIP va en «Releases», no en el repositorio.

Resultados por red: `docs/compatibility.md`.

## Ventana (`src/MediaDropDownloader`)

- `ModeloDescargar` (pantalla), `Ficha` (un enlace) y `TarjetaCola` (una descarga) no dependen de la
  ventana y tienen pruebas. `Cola` está en el núcleo: dos a la vez, avisa desde cualquier hilo.
- Colores y plantillas en `Estilos.xaml`. Todo control nuevo necesita nombre accesible y foco visible:
  `PruebasTeclado` recorre la pantalla con el tabulador y falla si no.
- `Servicios` es lo que comparten las tres pantallas: motores, ajustes, historial, registro y actualizador.
  `ModeloPrincipal` las une. Los ajustes se cambian siempre con `Servicios.Cambiar`, que guarda y avisa.
- Colores: `Themes/Oscuro.xaml` y `Themes/Claro.xaml`, con las mismas claves (lo comprueba una prueba). Usarlos
  con `DynamicResource`; con `StaticResource` no cambian al elegir otro aspecto.
- Los demás temas salen de esos dos cambiando el tono (`Tema.Colores`). `PruebasTeclado` comprueba el contraste de todos.
- Un estilo no puede llamarse como un color: lo tapa y, al dibujar, se cierra la ventana (hay prueba). Pasó con «Tarjeta».
- `PruebasTeclado` recoge los errores de dibujo con `Dispatcher.UnhandledException`: no llegan a quien espera.
- No poner `Padding` a un `ScrollViewer`: recorta el marco del foco. Va como `Margin` del contenido (hay prueba).
- `Dialogo` pregunta o pide un nombre con los colores de la app. Los modelos lo usan por `Confirmar` y `PedirNombre`.
- No crear `App` en las pruebas: ejecuta el arranque y abre otra ventana.
- La letra se toma de `src/MediaDropDownloader/Fonts/*.ttf`; si no está, se usa Segoe UI.

## Idiomas

- El texto se escribe en español en el código y ese texto es la clave: `Tr("Se guarda en {0}", x)`, `Cuantos(n, uno, varios)`
  si cambia con el número y `{b:T 'Descargar'}` en XAML. Las traducciones están en `Core/Languages/xx.json`.
  `PruebasIdiomas` falla si falta o sobra una frase, un dato o una forma del plural.
- No montar frases a trozos: en otros idiomas cambia el orden. Los registros y las marcas que busca `Fallos` no se traducen.
- Lo que se guarda va siempre en español (tema, `{título}` en el nombre) y se traduce al enseñarlo. Las listas fijas usan `Frase(...)`.
- Cambiar de idioma crea otra ventana con los mismos modelos (`VentanaPrincipal.Rehacer`); las descargas no se paran.
- Las pruebas van en español. Para otro idioma, `Idiomas.PonerEnEsteHilo`, que no molesta a las demás.
- Las cifras van siempre 0-9 (`Idiomas.Cultura`): WPF pondría las árabes y la letra no tiene su punto. `PrintWindow` devuelve
  la ventana árabe reflejada; en pantalla se ve bien (foto del Sandbox).
- El árabe da la vuelta a la ventana. Rutas, enlaces, tiempos y marcas de visto llevan `FlowDirection="LeftToRight"`.
- Con la variable `IMAGENES` en una carpeta, `PruebasTeclado` guarda cada pantalla en cada idioma. También falla si un botón corta su texto.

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

## Spotify (1.3, apartado 13 de la especificación; hechas las fases de la A a la G)

- `LectorSpotify` lee solo los títulos en `open.spotify.com/embed/...`: una petición, sin cookies y sin usar ni guardar la
  clave que trae la página. Contesta 200 aunque la lista no exista o sea privada: el 404 va dentro, en `pageProps.status`.
- Enseña 100 canciones como mucho y no dice cuántas hay. En las listas no da el álbum ni el año: salen de YouTube Music.
- `BuscadorMusica` busca en el catálogo de YouTube Music y, si no queda segura, también en YouTube. `Parecido` puntúa.
  Segura es sin ningún `Reparo`; con alguno, dudosa. Ante la duda, dudosa: es mejor preguntar que bajar otra canción.
- El catálogo da los títulos japoneses en letra latina si no se pide `lang=ja` (`Parecido.Idioma`).
- `spotify ... --guardar x.json` y `repasar x.json` vuelven a puntuar sin internet: usarlo al tocar `Parecido`.
- `ModeloSpotify` y `PantallaSpotify` ocupan el sitio de Descargar, como una lista. `Ficha.Canciones` guarda lo buscado al volver atrás.
  No se descarga mientras se busca: la cola y la búsqueda se quitarían el turno en `FrenoRedes`.
- La portada es de YouTube Music. La carátula de Spotify no se baja: sería otra petición y algo suyo.
- `Opciones.Cancion` lleva el título y el artista de la lista: mandan en el nombre, el historial y las etiquetas (`Argumentos.Etiquetas`).
  El año es el del disco, nunca el de subida; si no se sabe, vacío.
- `en_coleccion.clave` es el identificador en Spotify: con él no se vuelve a buscar lo que ya se tiene.
- Un 5xx de Spotify es pasajero (`TiempoAgotado`), no `PaginaCambiada`. Se ha visto un 504.
- En las pruebas, `Motores.RedDePrueba` contesta por Spotify y por las miniaturas.
- `docs/compatibility.md` es público: sin los enlaces ni los nombres de las listas de nadie.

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
- En `settings.json` solo van la ruta del archivo de cookies y los nombres de las redes con «siempre».
- Las pruebas usan perfiles inventados (`BancoDePruebas.Firefox`). No leer el Firefox de quien las ejecuta.

## Colecciones (1.3)

- `Colecciones.cs` tiene los tipos y `Historial` las guarda. Se reconocen por `OrigenColeccion.Clave` (el enlace), nunca por el nombre.
- A `history.db` solo se le añaden columnas y tablas (`Historial.Ampliar`): la 1.2 publicada tiene que poder seguir abriéndola. En
  `colecciones.busca`, que es UNIQUE, los nombres repetidos llevan un añadido invisible.
- `winsqlite3` viene sin hora local (`date(..., 'localtime')` da NULL): los días se calculan en C#. El SQLite de Python sí la tiene.
- `faltan` es lo pedido y no conseguido, con su motivo. `Servicios.EnCola` es lo que está de camino, que no cuenta como falta. Reintentar
  usa la tarjeta que ya haya en la cola.
- Los archivos no se mueven ni se renombran: el orden bueno es `en_coleccion.posicion`, y con él se reescribe el .m3u8.
- `ModeloHistorial` lleva las dos vistas y la colección abierta. `Fotos` es la misma lista para todas y cambia de estilo; dentro de una
  colección se agrupa por `Grupo` vacío, porque al quitar los grupos WPF no cambia de panel.
- Windows 11 no trae programa para .m3u8 y sí para .wpl: «Escuchar en orden» usa el que haya (`Carpetas.HayPrograma`).

## Recuperar la cola (1.3)

- `Pendiente` es lo que se apunta de cada descarga, en la tabla `pendientes` de `history.db`. `EnDisco` lo mantiene al día y
  `ModeloDescargar.Recuperar` lo lee al arrancar: todo entra en la cola en pausa y se pregunta en el sitio de la ficha.
- Al volver se busca otra vez (`SinAbrir`) y se baja desde cero: las direcciones de los archivos van firmadas y caducan. Por eso nunca se
  guardan (`Redes.SePuedeGuardar`), ni la sesión. De un directo o un enlace firmado solo se apunta la carpeta, para limpiarla.
- Lo ya hecho de una lista se queda con `hecho = 1` hasta que acaba entera: de ahí sale «12 de 39».
- Lo que falla sin arreglo (`Fallos.TieneArreglo`) no se recupera. Descartar no toca `faltan`; quitar de la cola, sí.
- Cada ventana marca lo suyo y tiene abierto `data/tmp/queue-*.open` mientras vive: otra ventana no le quita la cola.
- `ModeloDescargar.Tarjetas` son todas las descargas y `Filas`, lo que se ve: `TarjetaLista` junta las de una colección.
- Nunca tocar la cola ni esperar a una descarga dentro de `Historial.Junto`: tiene cogido el cerrojo de la base.

## Fragmento viéndolo (1.3)

- No usar `MediaElement`: en un Windows limpio no abre nada, porque necesita el Reproductor de Windows Media. FFmpeg da las imágenes
  (BGRA, 640 x 360, 25 por segundo) y el sonido por una tubería; `Reproductor` los acompasa y `SalidaAudio` suena con `waveOut`.
- `VistaPrevia` es la copia pequeña: 360p hasta 20 minutos, 240p hasta una hora y 144p si dura más. Vive en `data/tmp` y se borra al
  descargar, al buscar otra cosa o al cerrar (`ModeloDescargar.VistasBorradas`). Su duración real puede ser algo menor que la anunciada.
- `ModeloFragmento` escribe en `Ficha.Desde` y `Hasta`: las casillas y los tiradores son lo mismo. Si la vista previa falla, siguen valiendo.
- `Motores.Bajar` pide una sola vez más si la red rechaza con un 403 la dirección que acaba de dar (`Fallos.DireccionRechazada`). No
  insistir más ni hacerlo si piden sesión o que se espere.
- En las pruebas, `ModeloFragmento.ConSonido = false`. Teclas y ratón reales, solo dentro del Sandbox.

## Etiquetas (1.3)

- `EditorEtiquetas` (núcleo) lee con ffprobe y escribe con FFmpeg y `-c copy` en otro archivo de la misma carpeta. Antes de cambiarlo compara
  la huella del audio de los dos: si no es la misma, no se toca el original. Nunca recodificar.
- OPUS y OGG llevan las etiquetas en la pista y FFmpeg no sabe ponerles carátula: se escriben todas de nuevo desde un archivo FFMETADATA,
  con la imagen en `METADATA_BLOCK_PICTURE`. A WAV no le caben ni la carátula ni el artista del álbum.
- La imagen elegida se convierte siempre: así pierde los datos de la foto (dónde se hizo).
- `ModeloEtiquetas` es el panel y cada `HojaEtiquetas`, unas casillas. Lo escrito y sin guardar se conserva al mirar otra canción.
  En una canción, vaciar una casilla quita la etiqueta; en toda la colección, lo vacío no se toca.
- En una colección de música el panel sustituye al detalle; las acciones están en su botón «…» y en el botón derecho.
- `PruebasEtiquetas` usa el FFmpeg de `engines/bin` y se salta si no está. El resto de pruebas no lo necesita.

## Actualizar la aplicación (1.3)

- `ActualizadorApp` busca, baja, comprueba y prepara; `Relevo` cambia los archivos con la aplicación cerrada, y es siempre la versión
  ANTERIOR abierta desde `update/previous`; `Cambio` sabe poner y deshacer desde cualquier punto. La pantalla es `ModeloVersion`.
- Las dos versiones se hablan con `--update-step apply|back|repair`, `--just-updated`, `--self-test` (contesta 42) y `update/state.json`. No
  cambiar nunca esos nombres; al estado solo se le añaden datos.
- `Programa.Main` mira el estado antes de tocar WPF: si se cortó a mitad, abre el relevo con `repair`.
- La versión nueva no se da por buena hasta que enseña su ventana (`ModeloVersion.YaFunciona`). Si no, a los 90 segundos se deshace todo,
  también el historial y los ajustes.
- `Paquete.Propios` es la lista cerrada de archivos. Si WPF o las licencias cambian, hay que tocarla: `publish.ps1` falla si no coincide.
- La clave privada está en `%USERPROFILE%\.media-drop-downloader`, fuera del repositorio. No enseñarla, no copiarla, no crear otra: los
  programas ya instalados solo aceptan la suya. La pública es `Core/update-key.txt`.
- Para probar una actualización sin publicar: compilar con `-p:ServidorDePrueba=true -p:ClaveDeActualizacion=<otra>` y otra `-p:Version`. La
  variable `MDD_SERVIDOR` dice la carpeta que hace de GitHub. `publish.ps1` no lo activa nunca.
- `TraerDatos` copia primero el historial de la otra carpeta y suma sobre la copia. La antigua no se abre para escribir.

## Datos (`data/`)

- `settings.json` se escribe en otro archivo y se cambia de golpe. `history.db` usa el SQLite de Windows
  (`winsqlite3.dll`, en `Sqlite.cs`), sin bibliotecas añadidas. Si uno está estropeado se aparta, no se borra.
- `Plantilla` monta el nombre de archivo con texto y datos.
- Borrar manda a la Papelera solo lo apuntado en el historial, y lo que siga en disco no se quita de la lista.
- Sin otra carpeta elegida, se guarda en `downloads`, junto al programa.
- `Ubicaciones.PasarNombresAntiguos` cambia al arrancar los nombres de la 1.1 (`datos`, `ajustes.json`, `historial.db`...).
- `RutaGuardada` guarda la ruta completa y la relativa al programa, para el USB y para mover la carpeta.
- `Actualizador`: solo sitios oficiales, SHA-256 obligatorio, prueba el programa nuevo antes de ponerlo y deja el
  anterior en `bin/previous`. Una vez al día se pregunta si hay versiones nuevas; nunca se instalan solas.
- Al cerrar, `ModeloPrincipal.Cerrar` para los motores y espera: así no quedan restos en `data/tmp`.

## Comprobado en la documentación y el código de los motores (25-12-2026)

- gallery-dl publica sus `.exe` y `SHA256SUMS` en Codeberg; en GitHub ya no hay `.exe`.
- `yt-dlp --cookies ARCHIVO` también ESCRIBE en ese archivo. Pasarle siempre una copia
  temporal, nunca el original del usuario.
- Con `--cookies-from-browser firefox`, yt-dlp copia la base de cookies entera a TEMP
  (gallery-dl solo si no puede abrirla directamente). Si se mata el proceso, la copia
  se queda: usar una carpeta TEMP por proceso, borrarla siempre al terminar y limpiar
  `data/tmp` al arrancar.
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
