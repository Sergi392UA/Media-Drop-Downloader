MEDIA DROP DOWNLOADER {VERSION}
Downloads video, audio and photos from many sites. For 64-bit Windows 10 and 11.
(En español: LEEME.txt)


HOW TO USE IT

1. Extract the whole ZIP: right-click, “Extract All”. Don't open the app from
   inside the ZIP, because the other files would be missing.
2. Put the folder somewhere you can write to: Documents, the Desktop or a USB
   drive. It doesn't work in “Program Files”.
3. Open MediaDropDownloader.exe. There's nothing to install.

The app starts in the language of your Windows. You can change it in Settings.

The first time, Windows may show a warning, because the app has no digital
signature, which costs money. If you got the ZIP from someone you trust:
  - In “Windows protected your PC”: “More info”, then “Run anyway”.
  - In “The publisher could not be verified”: “Run”.
Nothing opens until you answer, and the warning may be behind another window.

Some antivirus programs may block the programs in the “bin” folder. If that
happens, the app will tell you which one is missing.


WHAT'S IN THE FOLDER

  MediaDropDownloader.exe   The app. The .dll files next to it are part of it.
  bin                       The programs that download and convert.
  licenses                  The licenses of those programs and of the typeface.
  data                      Your settings, history and thumbnails. Created by the app.
  downloads                 What you download. You can change this in Settings.
  update                    The previous version, if you have updated, so you can go back.

To take it to another computer, close the app and copy the whole folder.
When there's a new version, the app tells you and updates itself from Settings if you
want. You can also close it and extract the new ZIP over it: your data stays.
To remove it, delete the folder. Nothing else is left installed. Before that, take
anything you want to keep out of “downloads”: it's deleted with the folder.


COMING FROM ANOTHER FOLDER (1.2 OR BAJATODO 1.1)

In Settings, press “Bring my data” and choose the old folder. Your history,
collections and settings are copied. The old folder isn't changed, but don't delete
it: the files you downloaded are still inside.


PERMISSION

- Only save content that's yours or that you have permission to save. Being able to
  see something online doesn't mean it can be copied or published again.
- Downloading while signed in may go against a site's terms of use, and the site
  could limit or close your account. You decide when your session is used.
- The app doesn't bypass copy protection (DRM) or blocks, and it doesn't show private
  content your account can't see.


PRIVACY

- It sends no statistics and none of your data. It connects to the site of the link
  you paste and, to look for new versions, to the official pages of the programs in
  “bin”.
- Once a day it checks GitHub for a new version of the app. You can turn this off in
  Settings. Nothing is ever installed without asking you, and only what carries this
  app's signature is accepted.
- With a Spotify link, it reads its public page once, without cookies or an account, and
  only to get the titles. Then it looks for those songs on YouTube Music, which is where
  the audio comes from. The app isn't related to Spotify.
- It never asks for passwords. The browser session is off by default. If you turn it
  on in Settings, it's read when needed and never saved in the settings, the history
  or the log. Chrome, Edge and Brave protect their sessions, so they can almost never
  be used: Firefox does allow it.
- The queue is saved so you can pick it up if the app closes: the link, what you chose
  and the folder. It's erased when it finishes or when you discard it.
- Picking a clip while watching the video downloads a small copy to “data\tmp”. It's erased
  when you download the clip, search for something else or close the app.
- The “data” folder contains your history and your queue. Don't share it if you don't
  want others to see them.


LICENSE AND CODE

Media Drop Downloader is free software under the GPL 3 license (licenses\GPL-3.0.txt),
with no warranty. The code and new versions are at:
    https://github.com/Sergi392UA/Media-Drop-Downloader


PROGRAMS IT USES

They're independent projects, not related to this app. They run separately and are
included exactly as their authors publish them.

{MOTORES}
  Instrument Sans typeface OFL 1.1 (licenses\OFL.txt)
    https://github.com/Instrument/instrument-sans
  .NET, by Microsoft       its own license (licenses\NET.txt and NET-ThirdParty.txt)
    https://github.com/dotnet
