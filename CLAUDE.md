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
- No escribir interfaz hasta cerrar la fase 0.

## Comandos

Los motores van en `motores/bin` (no se suben al repositorio).

```powershell
dotnet build
dotnet test pruebas/Bajatodo.Pruebas                               # motor simulado, sin red
dotnet run --project src/Bajatodo.Consola -- analizar "<enlace>"   # redes reales, sin sesión
dotnet run --project src/Bajatodo.Consola -- descargar "<enlace>" [carpeta]
dotnet run --project src/Bajatodo.Consola -- probar <lista.txt> [carpeta]
dotnet publish src/Bajatodo -c Release -r win-x64 --self-contained # desde la fase 2, sin probar
```

Sin el SDK 10, añadir `-p:MarcoNet=net9.0-windows` a `build` y `test`. Es provisional: así se
ha probado todo hasta ahora. Con .NET 10 todavía no se ha compilado.

Resultados por red: `docs/compatibilidad.md`.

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
- `--embed-subs` solo funciona con mp4, webm y mkv, no con mov.
- `--live-from-start` es experimental y solo vale en unas pocas webs (YouTube, Twitch...).
- `gallery-dl.exe` lleva dentro yt-dlp y las DLL de Visual C++. Falta probarlo en un Windows
  limpio.
- Reddit bloquea a yt-dlp y gallery-dl sin sesión. Se usa `LectorReddit.cs`, que lee la página
  pública para incrustar. Si Reddit la cierra, decir que pide sesión: no esquivar el bloqueo.
