# Bajatodo

Aplicación portable de Windows para descargar vídeo, audio y fotos de YouTube, Instagram, Facebook, TikTok, X,
Reddit y otras muchas webs. Pegas el enlace, eliges la calidad y descargas.

**[Descargar la última versión](../../releases/latest)** (Windows 10 y 11 de 64 bits)

![Pantalla para pegar los enlaces](docs/imagenes/descargar.png)

## Cómo se usa

1. Descarga el archivo `Bajatodo-…-win-x64.zip`.
2. Extráelo entero: botón derecho, «Extraer todo». No lo abras desde dentro del ZIP.
3. Pon la carpeta donde puedas escribir, como Documentos o un USB, y abre `Bajatodo.exe`.

No hay que instalar nada. La primera vez, Windows avisa de que no conoce la aplicación, porque no lleva firma digital,
que es de pago. En «Windows protegió su PC» pulsa «Más información» y «Ejecutar de todas formas».

## Qué hace

- Vídeo, solo audio y fotos, con la calidad y el formato que elijas. También subtítulos, fragmentos y miniaturas.
- Listas, perfiles, historias y directos.
- Historial con búsqueda y colecciones. Se puede borrar desde ahí, y va a la Papelera.
- Nombres de archivo a medida y siete temas de color, en claro y en oscuro.
- Todo queda en su carpeta: ajustes, historial y descargas.

![Temas de color en Ajustes](docs/imagenes/ajustes.png)

## Lo que no hace

- No salta protecciones contra copia (DRM), CAPTCHA ni bloqueos, ni enseña contenido privado que tu cuenta no vea.
- No usa la sesión de Chrome, Edge o Brave si el navegador la cifra solo para él, que es lo normal ahora. Con Firefox
  o con un archivo de cookies sí se puede. Viene desactivado.
- No envía estadísticas ni pide contraseñas.

Hay cosas que todavía no se han probado, como las cuentas reales. Están apuntadas en
[docs/compatibilidad.md](docs/compatibilidad.md), con los resultados de cada red.

Guarda solo contenido tuyo o que tengas permiso para guardar. Descargar con tu sesión iniciada puede ir contra las
condiciones de uso de cada red.

## Compilarlo

Hace falta el SDK de .NET 10. Los motores (`yt-dlp.exe`, `gallery-dl.exe`, `ffmpeg.exe`, `ffprobe.exe` y `deno.exe`) van
en `motores/bin` y no están en este repositorio: descárgalos de sus páginas oficiales o cópialos de la carpeta `bin` del
ZIP.

```powershell
dotnet build
dotnet test pruebas/Bajatodo.Pruebas
powershell -ExecutionPolicy Bypass -File publicar.ps1
```

## Licencia

El código de Bajatodo tiene licencia [GPL 3.0](LICENSE). El ZIP lleva además programas independientes, cada uno con su
licencia:

| Programa | Licencia | Código |
| --- | --- | --- |
| yt-dlp | Unlicense; el `.exe`, GPL 3 | https://github.com/yt-dlp/yt-dlp |
| gallery-dl | GPL 2 | https://codeberg.org/mikf/gallery-dl |
| FFmpeg | GPL 3 | https://github.com/FFmpeg/FFmpeg |
| Deno | MIT | https://github.com/denoland/deno |

La letra es [Instrument Sans](https://github.com/Instrument/instrument-sans), con licencia OFL 1.1. Bajatodo no tiene
relación con esos proyectos ni con las redes que se nombran.
