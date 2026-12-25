<p align="center"><img src="docs/images/icon.png" width="112" alt=""></p>
<h1 align="center">Media Drop Downloader</h1>
<p align="center"><a href="README.md">English</a> · Español</p>

Aplicación portable de Windows para descargar vídeo, audio y fotos de YouTube, Instagram, Facebook, TikTok, X,
Reddit y otras muchas webs. Pegas el enlace, eliges la calidad y descargas.

**[Descargar la última versión](../../releases/latest)** (Windows 10 y 11 de 64 bits)

![Un vídeo listo para descargar, con sus calidades y la cola](docs/images/download.png)

<sub>El vídeo es [Big Buck Bunny](https://peach.blender.org), © Blender Foundation, CC BY 3.0.</sub>

## Cómo se usa

1. Descarga el ZIP cuyo nombre acaba en `win-x64.zip`. El que acaba en `-app.zip` es para actualizar desde la propia
   aplicación y no lleva los motores.
2. Extráelo entero: botón derecho, «Extraer todo». No lo abras desde dentro del ZIP.
3. Pon la carpeta donde puedas escribir, como Documentos o un USB, y abre `MediaDropDownloader.exe`.

No hay que instalar nada. La primera vez, Windows avisa de que no conoce la aplicación, porque no lleva firma digital,
que es de pago. En «Windows protegió su PC» pulsa «Más información» y «Ejecutar de todas formas».

## Qué hace

- Vídeo, solo audio y fotos, con la calidad y el formato que elijas. También subtítulos, fragmentos y miniaturas.
- Elige el fragmento viendo el vídeo, con una línea de tiempo y dos tiradores, o escribe las horas.
- Listas, perfiles, historias y directos.
- Historial con búsqueda y colecciones. Se puede borrar desde ahí, y va a la Papelera.
- Si la aplicación se cierra a medias, aunque sea de golpe, al abrirla puedes seguir con lo que quedó en la cola.
- Cada lista, álbum o perfil tiene su colección y su carpeta. Guarda el orden, recuerda lo que falta y busca lo nuevo.
- Etiquetas y carátula de tu música, canción a canción o de toda la colección, sin volver a codificar el audio.
- Listas, álbumes y canciones públicas de Spotify: lee los títulos, busca cada canción en YouTube Music y te deja revisar
  las dudosas antes de descargar. Lee las 100 primeras de cada lista.
- Nombres de archivo a medida y siete temas de color, en claro y en oscuro.
- Diez idiomas: inglés, español, chino simplificado, hindi, árabe, francés, bengalí, portugués, ruso e indonesio. Sale en
  el de tu Windows y se puede cambiar en Ajustes.
- Avisa cuando hay una versión nueva y se actualiza sola si se lo pides, sin tocar tus descargas ni tus datos. Se puede
  volver a la anterior.
- Todo queda en su carpeta: ajustes, historial y descargas.

![Historial ordenado en colecciones](docs/images/collections.png)

![Temas de color en Ajustes](docs/images/settings.png)

## Lo que no hace

- No salta protecciones contra copia (DRM), CAPTCHA ni bloqueos, ni enseña contenido privado que tu cuenta no vea.
- No usa la sesión de Chrome, Edge o Brave si el navegador la cifra solo para él, que es lo normal ahora. Con Firefox
  o con un archivo de cookies sí se puede. Viene desactivado.
- No descarga nada de Spotify ni tiene relación con esa empresa. De allí solo lee los títulos.
- No envía estadísticas ni pide contraseñas.

## A qué se conecta

- A la red del enlace que pegas.
- A `open.spotify.com` y YouTube Music, solo si el enlace es de Spotify: lee los títulos una vez, sin cookies ni cuenta.
- A GitHub, una vez al día, para ver si hay una versión nueva. Se apaga en Ajustes, en «Avisar cuando haya una versión
  nueva».
- A las páginas oficiales de los motores, una vez al día, para lo mismo.

Nunca instala nada sin preguntar. Una versión nueva solo se instala si lleva la firma de esta aplicación, y si no llega a
abrirse, vuelve sola a la que tenías.

Hay cosas que todavía no se han probado, como las cuentas reales. Están apuntadas en
[docs/compatibility.md](docs/compatibility.md), con los resultados de cada red.

Guarda solo contenido tuyo o que tengas permiso para guardar. Descargar con tu sesión iniciada puede ir contra las
condiciones de uso de cada red.

## Si vienes de la 1.2 o de Bajatodo

La 1.2 no avisa de las versiones nuevas. Descarga el ZIP, extráelo en otra carpeta y, en Ajustes, pulsa «Traer mis datos» y
elige la carpeta antigua. Se copian el historial, las colecciones y los ajustes, y la antigua no se cambia. No la borres: tus
descargas siguen dentro. También vale con la 1.1, cuando la aplicación se llamaba Bajatodo.

## Traducciones

Los textos están en [`src/MediaDropDownloader.Core/Languages`](src/MediaDropDownloader.Core/Languages), un archivo por
idioma. Salvo el español, se han traducido con IA y no los ha revisado ningún hablante nativo. Se agradecen correcciones.

## Compilarlo

Hace falta el SDK de .NET 10. Los motores (`yt-dlp.exe`, `gallery-dl.exe`, `ffmpeg.exe`, `ffprobe.exe` y `deno.exe`) van
en `engines/bin` y no están en este repositorio: descárgalos de sus páginas oficiales o cópialos de la carpeta `bin` del
ZIP.

```powershell
dotnet build
dotnet test tests/MediaDropDownloader.Tests
powershell -ExecutionPolicy Bypass -File publish.ps1
```

## Licencia

El código de Media Drop Downloader tiene licencia [GPL 3.0](LICENSE). El ZIP lleva además programas independientes, cada uno con su
licencia:

| Programa | Licencia | Código |
| --- | --- | --- |
| yt-dlp | Unlicense; el `.exe`, GPL 3 | https://github.com/yt-dlp/yt-dlp |
| gallery-dl | GPL 2 | https://codeberg.org/mikf/gallery-dl |
| FFmpeg | GPL 3 | https://github.com/FFmpeg/FFmpeg |
| Deno | MIT | https://github.com/denoland/deno |

La letra es [Instrument Sans](https://github.com/Instrument/instrument-sans), con licencia OFL 1.1. Media Drop
Downloader no tiene relación con esos proyectos ni con las redes que se nombran.
