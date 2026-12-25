<p align="center"><img src="docs/images/icon.png" width="112" alt=""></p>
<h1 align="center">Media Drop Downloader</h1>
<p align="center">English · <a href="README.es.md">Español</a></p>

A portable Windows app for downloading video, audio and photos from YouTube, Instagram, Facebook, TikTok, X, Reddit and
many other sites. Paste the link, choose the quality and download.

**[Download the latest version](../../releases/latest)** (Windows 10 and 11, 64-bit)

![A video ready to download, with its qualities and the queue](docs/images/download.png)

<sub>The video is [Big Buck Bunny](https://peach.blender.org), © Blender Foundation, CC BY 3.0.</sub>

## How to use it

1. Download the ZIP whose name ends in `win-x64.zip`. The one ending in `-app.zip` is what the app uses to update itself,
   and it doesn't include the engines.
2. Extract all of it: right-click, “Extract All”. Don't open the app from inside the ZIP.
3. Put the folder somewhere you can write to, such as Documents or a USB drive, and open `MediaDropDownloader.exe`.

There's nothing to install. The first time, Windows warns that it doesn't know the app, because it isn't digitally
signed (signing costs money). In “Windows protected your PC”, press “More info” and then “Run anyway”.

## What it does

- Video, audio only and photos, in the quality and format you choose. Also subtitles, clips and thumbnails.
- Pick a clip while watching the video, on a timeline with two handles, or type the times.
- Playlists, profiles, stories and live streams.
- A history you can search and sort into collections. Files deleted from there go to the Recycle Bin.
- If the app closes halfway, even abruptly, you can pick up the rest of the queue when you open it again.
- Lists, albums and profiles get their own collection and folder. It keeps their order, remembers what's missing and
  finds what's new.
- Edit your music's tags and cover, one song at a time or the whole collection, without re-encoding the audio.
- Public Spotify playlists, albums and songs: it reads the titles, looks for each song on YouTube Music and lets you
  review the unsure ones before downloading. It reads the first 100 songs of each playlist.
- Custom file names and seven color themes, light and dark.
- Ten languages: English, Spanish, Simplified Chinese, Hindi, Arabic, French, Bengali, Portuguese, Russian and
  Indonesian. It starts in the language of your Windows, and you can change it in Settings.
- It tells you when there's a new version and updates itself if you ask it to, without touching your downloads or data.
  You can go back to the previous one.
- Everything stays in its own folder: settings, history and downloads.

![History sorted into collections](docs/images/collections.png)

![Color themes in Settings](docs/images/settings.png)

## What it doesn't do

- It doesn't bypass copy protection (DRM), CAPTCHAs or blocks, and it doesn't show private content your account can't see.
- It can't use your Chrome, Edge or Brave session when the browser encrypts it for itself, which is now the usual case.
  Firefox or a cookies file do work. This option is off by default.
- It downloads nothing from Spotify and isn't related to that company. It only reads the titles there.
- It doesn't collect statistics or ask for passwords.

## What it connects to

- The site of the link you paste.
- `open.spotify.com` and YouTube Music, only for Spotify links: it reads the titles once, without cookies or an account.
- GitHub, once a day, to see if there's a new version. You can turn this off in Settings, under “Tell me when there's a new
  version”.
- The engines' official pages, once a day, for the same reason.

It never installs anything without asking. A new version is only installed if it carries this app's signature, and if it
doesn't open, the app goes back to the one you had.

Some things haven't been tested yet, such as real accounts. They're listed in
[docs/compatibility.md](docs/compatibility.md) (in Spanish), with the results for each site.

Only save content that's yours or that you have permission to save. Downloading while signed in may go against each
site's terms of use.

## Coming from 1.2 or Bajatodo

Version 1.2 doesn't tell you about new versions. Download the ZIP, extract it to a different folder and, in Settings, press
“Bring my data” and choose the old folder. Your history, collections and settings are copied, and the old folder isn't
changed. Don't delete it: your downloads are still inside. This also works with 1.1, when the app was called Bajatodo.

## Translations

The texts are in [`src/MediaDropDownloader.Core/Languages`](src/MediaDropDownloader.Core/Languages), one file per
language. Except for Spanish, they were translated with AI and haven't been reviewed by native speakers. Corrections are
welcome.

## Building it

You need the .NET 10 SDK. The engines (`yt-dlp.exe`, `gallery-dl.exe`, `ffmpeg.exe`, `ffprobe.exe` and `deno.exe`) go in
`engines/bin` and aren't in this repository: download them from their official sites or copy them from the `bin` folder
in the ZIP.

```powershell
dotnet build
dotnet test tests/MediaDropDownloader.Tests
powershell -ExecutionPolicy Bypass -File publish.ps1
```

The code and its comments are in Spanish.

## License

The code of Media Drop Downloader is licensed under [GPL 3.0](LICENSE). The ZIP also contains independent programs, each
with its own license:

| Program | License | Code |
| --- | --- | --- |
| yt-dlp | Unlicense; the `.exe`, GPL 3 | https://github.com/yt-dlp/yt-dlp |
| gallery-dl | GPL 2 | https://codeberg.org/mikf/gallery-dl |
| FFmpeg | GPL 3 | https://github.com/FFmpeg/FFmpeg |
| Deno | MIT | https://github.com/denoland/deno |

The typeface is [Instrument Sans](https://github.com/Instrument/instrument-sans), under the OFL 1.1 license. Media Drop
Downloader isn't related to those projects or to the sites mentioned.
