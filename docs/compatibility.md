# Compatibilidad

La tabla es sin sesión iniciada.

Probado el 25-12-2026 desde una conexión, con yt-dlp 2026.12.12, gallery-dl 1.32.23, Deno
2.9.10 y FFmpeg 9.1. Los enlaces son públicos y salen de las pruebas de yt-dlp y gallery-dl;
el usuario los ha dado por válidos para la fase 0. Son pocos y algunos antiguos, así que la
tabla orienta, pero no garantiza que funcione cualquier enlace de esa red.

«Correcto» significa descargado y decodificado entero con FFmpeg sin errores.

| Red | Contenido | yt-dlp | gallery-dl | ¿Pide sesión? |
|---|---|---|---|---|
| YouTube | vídeo | correcto (1 de 1) | no se usa | no |
| Instagram | reel y vídeos | correcto (4 de 4) | error 401 | no, con yt-dlp |
| Instagram | foto y carrusel de fotos | correcto (2 de 2), en modo «yt-dlp-fotos» | error 401 | no, con yt-dlp |
| Facebook | vídeo | correcto (2 de 3) | correcto (1 de 3), con imagen y sonido en archivos separados | a veces |
| Facebook | foto suelta | no compatible | correcto (1 de 1) | no en esta prueba |
| TikTok | vídeo | correcto (1 de 1) | correcto (1 de 1) | no |
| TikTok | fotos | no compatible | correcto (1 de 1), con la música en MP3 | no |
| X | vídeo | correcto (2 de 3) | correcto (2 de 3) | no |
| X | varias imágenes | no hay vídeo | correcto (1 de 1) | no |
| Reddit | vídeo | pide cuenta | bloqueado | no, con «reddit-publico» (3 de 3) |
| Reddit | foto suelta | pide cuenta | bloqueado | no, con «reddit-publico» (3 de 3) |
| Reddit | galería | pide cuenta | bloqueado | no, con «reddit-publico» (2 de 2) |
| Bluesky | imagen | no hay vídeo | correcto (1 de 1) | no |

## Detalles

- **Instagram, fotos.** yt-dlp entrega las fotos como miniaturas a tamaño completo (1080
  píxeles de ancho en las probadas) con `--ignore-no-formats-error --skip-download
  --write-thumbnail`. Los carruseles con fotos y vídeos mezclados están resueltos en el código
  y en una prueba simulada, pero no se han probado con uno real.
- **Facebook.** El vídeo que falla responde «No video found», que tanto puede ser borrado como
  que pida sesión.
- **X.** El vídeo que falla estaba en un servidor que ya no existe.
- **Reddit.** yt-dlp responde «Account authentication is required» y gallery-dl «You've been
  blocked by network security». `LectorReddit.cs` usa en su lugar `embed.reddit.com`, la página
  que Reddit ofrece para incrustar publicaciones en otras webs, y `oembed` para el título y el
  autor. No envía cookies ni se hace pasar por un navegador.
  - Admite el enlace completo, `/gallery/`, `redd.it` y el que copia el móvil (`/s/`).
  - La primera respuesta puede llegar a medias: se reintenta hasta dos veces.
  - No sirve para perfiles, comunidades enteras ni publicaciones que solo enlazan a otra web.
    Con contenido para adultos o de comunidades privadas no se ha probado.
  - Depende de cómo sea esa página: si Reddit la cambia, hay que actualizar la app, no un motor.
- **YouTube.** En un vídeo 4K se han leído las ocho calidades con su tamaño (analizado; la
  descarga se cortó a propósito para probar la cancelación).

## Formatos probados (fase 1)

Descargas reales con la consola, decodificadas enteras con FFmpeg, salvo los subtítulos sueltos,
de los que solo se ha mirado que no estén vacíos.

| Qué | Resultado |
|---|---|
| MP4, MKV, WEBM y MOV | correcto (YouTube); también MOV desde Facebook y MKV desde Reddit |
| MP3, M4A, OPUS, FLAC y WAV | correcto (YouTube); también MP3 desde X y SoundCloud |
| Carátula en MP3 y M4A | correcto |
| Subtítulos del autor | dentro de MP4, WEBM y MOV; aparte (.srt) con MKV |
| Subtítulos automáticos | dentro de MP4 |
| Miniatura aparte | correcto, con el mismo nombre que el vídeo |
| Fragmento de 7,5 s | correcto, dura 7,5 s |
| Fotos a PNG y a JPG | PNG correcto (Instagram y TikTok). A JPG, las de Reddit |
| Pausar y continuar | YouTube siguió desde el 41 % y una galería de Reddit desde el 33 % |

- **WEBM no se fabrica.** Si la red no lo ofrece (TikTok, por ejemplo), la app dice que ese
  formato no existe en el enlace. Convertir a WEBM sería muy lento.
- **MOV.** yt-dlp baja un MKV y FFmpeg crea el MOV. Si el vídeo no es H.264 ni HEVC hay que
  convertir la imagen, y en 4K eso tarda.
- **Instagram** no da el tamaño de los vídeos: la calidad sale sin él.

## Desde la ventana (fase 2)

Manejada con la automatización de Windows, a 125 % de escala: vídeo, MP3 y miniatura de YouTube a la vez
con pausa, vídeo con subtítulos en inglés dentro, carrusel de 5 fotos de Instagram, vídeo de TikTok, vídeo
de Reddit y 4 fotos de X. También el aviso de carpeta sin permiso y cerrar con una descarga en marcha.

## Historial, Ajustes y motores (fase 3)

Con descargas reales de YouTube, Reddit, X, Instagram y TikTok: quedan en el historial con su miniatura, se
buscan sin tildes, se avisa si se repiten y se detecta el archivo movido. Límite de 1 MB/s: 8 s frente a 3 s.

Actualización real de yt-dlp desde GitHub en una copia aparte, partiendo de un programa más viejo: SHA-256
correcto, la versión anterior guardada y vuelta atrás. Cerrar a mitad de la descarga deja el motor que había.
FFmpeg, gallery-dl y Deno: se ha consultado su última versión de verdad, pero instalarlos solo se ha probado
con FFmpeg y con archivos simulados.

Copia portátil en una carpeta con espacios y tildes, renombrada después: el historial encuentra los archivos.

## Sesión de Firefox y archivo de cookies (fase 4)

Probado con un perfil de Firefox inventado, cookies falsas y un servidor local que exige sesión. **No se ha
probado con ninguna cuenta real ni con ninguna red real.**

- Con yt-dlp y gallery-dl de verdad: primero se intenta sin cookies, se ofrece la sesión y, al aceptarla, el
  servidor la recibe y se descarga. También si la web la pide al descargar y no al buscar. No quedan copias en
  `datos/tmp` ni el valor de la cookie en ajustes, historial o registro.
- Mientras Firefox está abierto, lo último está en `cookies.sqlite-wal`, que los motores no leen. Por eso se les
  da una copia completa, que además solo lleva las cookies de esa red y se borra al terminar.
- El archivo cookies.txt solo se ha probado con el motor simulado.
- Los nombres de las cookies de sesión (`sesion` en `redes.json`) no se han comprobado con cuentas reales. Si una
  red cambia el suyo, Ajustes dirá «Solo contenido público» aunque haya sesión.

## Sesión de otros navegadores (25-12-2026)

- yt-dlp 2026.12.12 y gallery-dl 1.32.23 solo descifran en Windows las cookies `v10` de los navegadores basados en
  Chromium. Chrome, Edge y Brave actuales usan `v20`, atado al propio navegador
  ([incidencia 10927 de yt-dlp](https://github.com/yt-dlp/yt-dlp/issues/10927), abierta). La aplicación lo detecta, lo explica
  y no intenta saltárselo.
- Probado con Edge 159 de verdad, un perfil nuevo en otra carpeta y cookies inventadas: con esa carpeta aparte guarda en
  `v10`, y la cookie llega a un servidor local con los dos motores. Con ese Edge abierto, sale «Sin mirar: navegador abierto».
- `v20`, Brave, Chrome y la elección entre varios: con carpetas inventadas. Opera, Vivaldi y Chromium, sin probar.

## Listas, perfiles, historias y directos (fase 5)

Sin sesión, con la app. «Lee» es que enseña la primera página de 30; «baja», que además se han descargado dos o
más publicaciones desde la ventana.

| Enlace | Resultado |
|---|---|
| YouTube, canal | lee sus apartados (Vídeos, Directos, Shorts) y la segunda página |
| YouTube, lista | lee (11 vídeos) |
| TikTok, perfil | baja |
| Bluesky, perfil | baja (foto y vídeo) |
| Facebook, fotos de una página | baja |
| Pinterest, perfil | lee sus tableros, que se abren uno a uno |
| Twitch, vídeos de un canal; SoundCloud, perfil | lee |
| Instagram, perfil e historias; X, perfil | piden sesión; con ella no se ha probado |
| Reddit, perfil o comunidad | no se puede sin cuenta |
| Directo que no ha empezado o apagado (YouTube, TikTok) | lo explica |

- **Directos.** Cuatro grabaciones de una emisión de YouTube paradas a mano. En la primera, el último fotograma
  quedó a medias; desde que se recorta, las otras tres se decodifican enteras sin errores. Dos son «desde ahora» y
  una «desde el principio», que en unos segundos recogió 3 min 40 s ya emitidos.
- Los números de página no significan lo mismo: en yt-dlp `1:30` incluye el 30; en gallery-dl hay que escribir `1-30`.
- YouTube no da la fecha exacta en las listas: se enseña «hacia 23/12/2026» y el filtro usa esa.
- Instagram contesta que la cuenta no existe a quien no ha iniciado sesión. La app lo trata como «pide sesión».
- En Bluesky los vídeos salen sin miniatura en la cuadrícula: gallery-dl no la da.

## Paquete portable (fase 6)

Compilado con .NET 10 (SDK 10.0.405). ZIP de 216 MB, 478 MB extraído.

**En un Windows limpio** (Windows Sandbox, Windows 11 Enterprise 10.0.26100, sin .NET moderno ni Visual C++), con
`tests/clean/run.ps1`: los cuatro motores arrancan, la ventana se abre en 3,8 s, se descargan un vídeo de
YouTube, 5 fotos de Instagram y 4 de X en la carpeta Descargas normal, el vídeo se decodifica entero, se cierra y no
quedan restos.

En el equipo de desarrollo, con el ZIP extraído:

| Qué | Resultado |
|---|---|
| Extraer con el Explorador en una ruta con espacios, tildes, ñ y paréntesis | correcto, y descarga |
| Usar el .NET instalado | no lo usa: todo lo que carga es suyo o de Windows |
| Sin Visual C++, simulado con DLL rotas delante de las del sistema | gallery-dl y yt-dlp descargan: llevan las suyas |
| Archivos fuera de su carpeta | nada en TEMP |
| Cambiar de letra, simulado con `subst` (de X: a Y:) | el historial encuentra los archivos |
| Abrir el `.exe` solo, como al hacerlo desde dentro del ZIP | avisa de que hay que extraerlo entero |
| Quitar gallery-dl y yt-dlp de `bin` | avisa y se reponen desde Ajustes, con la descarga real |
| Carpeta sin permiso de escritura | avisa y no se abre |
| Tiempo en abrir | 1 segundo |

Al abrirlo una vez como desde el Explorador y con la marca de «descargado de internet», tardó 78 s. En el Windows limpio se
ha visto el motivo más probable: Windows enseña un aviso («No se pudo comprobar el editor») y no abre nada hasta que se contesta.
Sin pasar por ese aviso abre en 1 s, también con la marca.

## Versión 1.2: nombre, icono e idiomas

| Qué | Resultado |
|---|---|
| Prueba completa en Windows Sandbox, con la app en inglés | correcta: 10 archivos de tres redes, sin restos |
| Las cinco pantallas en los diez idiomas, a 760 y 1280 puntos de ancho | ningún botón corta su texto |
| Árabe | la ventana va de derecha a izquierda; rutas, enlaces y cifras, no |
| Cambiar de idioma con la app abierta | unos 0,3 s, sin cerrarla |
| Pasar de la 1.1 (carpeta creada por la 1.1.0 publicada) | conserva historial, miniatura, ajustes y archivos |

En el historial, el detalle de cada descarga («Vídeo 240p, 0:19») se queda en el idioma que había al descargarla.

## Spotify: buscar las canciones en YouTube Music (1.3, fase A)

Probado el 25-12-2026 con la consola y tres listas públicas del usuario. De Spotify solo se leen los títulos; no se
descarga nada. «Segura» es que coinciden el título, quien canta, la duración (3 segundos como mucho) y la versión.
«Dudosa» es que falla algo y hay que confirmarla.

| Lista | Canciones | Seguras | Dudosas | Sin encontrar | Tiempo |
|---|---|---|---|---|---|
| Larga y variada | 98 | 97 | 1 | 0 | unos 9 min, en dos tandas |
| Openings, con muchas versiones | 58 | 50 | 8 | 0 | 5 min 22 s |
| Bandas sonoras, piano y aceleradas | 30 | 27 | 3 | 0 | 2 min 46 s |
| Total | 186 | 174 (94 %) | 12 (6 %) | 0 | 5,5 s por canción |

- Se han revisado una a una por título, artista, disco y duración, y no se ha visto ninguna segura equivocada. No se
  han escuchado ni descargado.
- En 10 de las 12 dudosas la primera propuesta parece la buena (en tres, subida por un canal que no es el oficial). De
  las otras dos, una es una versión de otro grupo y la otra no se sabe.
- Las reglas se afinaron con estas mismas listas, así que con otras el acierto puede ser menor. Una canción de los
  openings y otra de las bandas sonoras se repitieron con la regla ya corregida, y las demás se volvieron a puntuar.

Las dos formas de buscar, con una muestra de 47 de esas canciones:

| Forma | Seguras | Peticiones por canción | Tiempo de cada búsqueda |
|---|---|---|---|
| Solo YouTube (`ytsearch`) | 17 de 47 | 1 | 4,2 s |
| Catálogo de YouTube Music y, si no queda segura, YouTube | 42 de 47 | 2, o 3 si hay duda | 4,1 s, más los detalles |

- En YouTube salen sobre todo videoclips, con otra duración, y vídeos con la letra subidos por otra gente.
- El catálogo da la grabación del disco, con álbum y casi siempre año, pero sin la duración: hay que pedirla aparte.
- Con una pausa de 2 a 3 segundos entre peticiones no ha habido ningún 429. Parar al recibirlo solo se ha probado con el
  motor simulado.
- La página de Spotify no dice cuántas canciones tiene la lista. Con una pública de más de 100 se ha visto que corta en
  100 y que sale el aviso. Una lista que no existe da 404; con una privada de verdad no se ha probado.
- También se han leído un álbum y una canción sueltos.

## Sin probar

De la 1.2: ningún hablante nativo ha leído las traducciones; un Windows instalado en otro idioma; cambiar de idioma con
una descarga real a medias.

De la fase 6: Windows 10, un USB de verdad (velocidad y formato exFAT) y otros antivirus.


De la 1.1: el clic derecho con el ratón de verdad (sí con la tecla de menú, que sigue el mismo camino), borrar en una
unidad sin Papelera y las sesiones reales de cualquier navegador.

De la fase 5: Instagram y X con sesión, historias y álbumes reales, grabaciones de más de medio minuto, directos
de otras redes, el aviso al cerrar con una grabación en marcha (cerrar guardándola sí tiene prueba simulada), un
corte de red durante un directo y listas de miles de elementos.

De la fase 4: todo lo que necesita una cuenta real, un Firefox de verdad (también el de la tienda de Microsoft),
Reddit con sesión y el cuadro para elegir el archivo de cookies.


De la fase 3: ver el aviso de cola terminada (Windows lo acepta, pero no se ha llegado a ver), el aspecto
«Como Windows» al cambiar Windows de claro a oscuro y el cuadro «Cambiar» carpeta.

De la ventana: el botón «Pegar y buscar» con el portapapeles real (se ha probado con uno simulado), «Abrir»,
«Ver en su carpeta», el cuadro para elegir otra carpeta, un lector de pantalla de verdad y escalas de
pantalla distintas del 125 %.

Carrusel mixto real, disco lleno de verdad y un 429 real.

## Actualizar la aplicación y traer los datos (fase G de la 1.3)

Probado el 25-12-2026 en Windows Sandbox, un Windows limpio, con programas de verdad: una 1.3.0, una 1.4.0 y dos versiones rotas a
propósito, firmadas con una clave de prueba. GitHub lo hacía una carpeta, porque no se ha publicado nada.

| Prueba | Resultado |
|---|---|
| Aviso, «Actualizar ahora» y volver a abrir | queda la 1.4.0; `data`, `downloads`, `bin` y un archivo ajeno, iguales |
| «Volver a la 1.3» | vuelve, con los datos de ahora, y ya no avisa de la 1.4 |
| Una versión que se cierra al abrirse, después de cambiar los ajustes | en unos segundos vuelve la 1.3.0, con los ajustes de antes |
| Una versión que se queda colgada sin enseñar la ventana | vuelve sola a los 90 segundos |
| Matar el programa que cambia los archivos | al abrir la aplicación se arregla sola, sin mezclar versiones |
| Otra ventana de la misma copia abierta | lo dice y no empieza |
| Actualizar con un vídeo de 1,4 GB bajando | pregunta, lo pone en pausa y, ya en la 1.4.0, ofrece seguir con él; ningún motor se queda vivo |
| Preguntar al GitHub de verdad, desde la 1.3.0 definitiva | contesta que no hay nada más nuevo que la 1.2.0 |
| Actualizarse desde el GitHub de verdad, ya publicada la 1.3.0, con una copia de ensayo numerada 1.2.9 y la clave real (26-12-2026, Windows Sandbox) | la encuentra, la instala en 20 s y los archivos son los publicados; lo de la persona queda igual |
| Traer los datos de la 1.2.0 publicada, con dos descargas | aparecen en el historial; en la carpeta antigua no cambia ni un byte |

- Las pruebas automáticas cortan el cambio en cada paso, uno a uno, y comprueban que siempre queda una versión entera que se abre.
- Sin probar: un corte de luz real, un antivirus que se meta por medio y una carpeta en un USB.

## Pantalla de Spotify (fase C de la 1.3)

Probado el 25-12-2026 en la ventana, con dos listas públicas de 30 y 98 canciones.

| Qué | Resultado |
|---|---|
| Buscar una lista de 30 canciones | 27 seguras y 3 dudosas, en unos 130 segundos |
| Parar, descargar cuatro en MP3 | en su carpeta, numeradas, a 320 kbps, con título y artista de la lista y su .m3u8 |
| Volver a abrir la misma lista | reconoce las descargadas y solo busca las demás |
| Lista que no existe | explica que no existe o es privada, y cómo hacerla pública |
| Spotify contesta 504 (pasó una vez) | dice que ha tardado demasiado y ofrece reintentar |

- Una canción de la lista trae el nombre del artista mal escrito en la propia página de Spotify, y por eso queda dudosa.
- El año sale de la descripción de YouTube Music. Si no está, se deja vacío.
- Sin probar en la ventana con Spotify de verdad: el aviso de las 100 canciones (las listas usadas tienen menos), un
  álbum, una canción suelta y un 429. Tienen pruebas sin red.
- «Escuchar» y pegar un enlace a mano tampoco se han pulsado con el navegador de verdad: tienen pruebas sin red.

## Elegir un fragmento viéndolo (fase F de la 1.3)

Probado el 25-12-2026 en la ventana, con descargas reales y también en Windows Sandbox.

| Prueba | Resultado |
|---|---|
| Reproductor de WPF en un Windows limpio | no abre nada, tampoco H.264: necesita el Reproductor de Windows Media. Por eso las imágenes y el sonido los saca FFmpeg |
| La aplicación en ese mismo Windows, sin altavoces | se ve, se reproduce y descarga el fragmento |
| Vídeo de YouTube de 10 minutos | lista en unos 7 segundos |
| Dos fragmentos de un vídeo, de 8 y de 6,5 segundos | dos archivos, con esa duración exacta |
| Fragmento de 7,5 segundos de un audio de SoundCloud | se ven las ondas; duración exacta |
| Vídeo vertical de TikTok | se ve entero, con los lados vacíos |
| Flechas, Mayús + flechas, Re Pág, Av Pág, Inicio, Fin, Espacio, arrastrar y pulsar en la línea | correcto, con teclado y ratón reales en Windows Sandbox |
| Matar la aplicación con la vista previa abierta | al volver a abrirla se borra la copia |
| Ventana de 775 x 525 a 1280 x 860, claro y oscuro, y las pantallas en los diez idiomas | sin botones cortados |

- YouTube rechaza al azar (error 403) direcciones que acaba de dar, sobre todo las del sonido suelto: 4 de 8 intentos. Se pide una
  sola vez más, también en las descargas normales. Ese segundo intento se ha probado con el motor simulado.
- El sonido se ha medido, pero nadie lo ha escuchado: empieza 11 milésimas después de lo previsto.
- La copia de un vídeo de 4 horas y media (125 MB, 40 segundos) se midió con yt-dlp, no en la ventana.

## Recuperar la cola (fase E de la 1.3)

Probado el 25-12-2026 en la ventana, con una lista pública de YouTube de 11 vídeos en MP3 y un vídeo suelto.

| Prueba | Resultado |
|---|---|
| Matar la aplicación con 2 de 11 guardadas | al abrir pregunta, con «2 de 11»; ningún motor se queda vivo y se borra la carpeta temporal |
| Continuar todo | sigue por la tercera; la que estaba a medias empieza de nuevo |
| Cerrar con descargas en marcha | avisa, cierra en medio segundo y no deja carpetas temporales |
| Descartar | vacía la cola, no vuelve a preguntar y la colección dice que faltan 8 |
| Reintentar las 8 desde la colección | una sola tarjeta; terminan las 8 |
| Mil descargas inventadas en la cola, en pausa | abre y pregunta en 2,4 s; al desplegar la lista, la ventana se para cerca de un segundo |

- Con el motor simulado: directos, dos ventanas a la vez, sesión, enlaces firmados, un 429 y una colección deshecha.
- Sin probar: un corte de luz de verdad, y recuperar algo que necesite la sesión del navegador.
- Las fotos elegidas de un álbum se piden por su sitio: si el álbum cambia antes de continuar, podrían ser otras.

## Etiquetas (fase D de la 1.3)

Probado el 25-12-2026 en la ventana, con descargas reales de YouTube y YouTube Music.

| Prueba | Resultado |
|---|---|
| Cambiar una canción y toda la colección en MP3, M4A, OPUS, FLAC y WAV | el audio queda igual, byte a byte; se conserva lo demás |
| Verlas en las propiedades de Windows | salen en MP3, M4A, OPUS y FLAC; en WAV, Windows no enseña el título ni antes ni después |
| Guardar con la canción abierta en otro programa | avisa y no toca el archivo |
| Año mal escrito, título vacío | lo dice y no guarda |
| Ventana de 775 x 525 a 1280 x 1150, y las pantallas en los diez idiomas | sin botones cortados |

- Poner una carátula tiene pruebas con FFmpeg en los cinco formatos, pero no se ha elegido la imagen en el cuadro de Windows.
- Sin probar en el móvil, en un coche ni en otros reproductores.

## Colecciones (fase B de la 1.3)

Probado el 25-12-2026 en la ventana, con datos inventados y con dos descargas reales.

| Prueba | Resultado |
|---|---|
| Álbum de Bandcamp, 3 de 29 canciones en MP3 | colección, carpeta, numeración, carátula, autor y duración |
| Lista de YouTube, 3 de 19 vídeos | colección y carpeta, sin numerar |
| Abrir un historial con el esquema de la 1.2 | conserva descargas, miniaturas y colecciones |
| Abrir ese historial, ya ampliado, con la 1.2.0 publicada | se ve entero, también las colecciones nuevas |
| Ventana de 775 x 525 a 1700 x 1000, y las pantallas en los diez idiomas | sin textos ni botones cortados |

Sin probar con una red real: un perfil de Instagram o de TikTok, reintentar lo que falta y buscar lo nuevo (sí con el motor
simulado). Tampoco se ha confirmado que el reproductor de Windows abra la lista de «Escuchar en orden».
