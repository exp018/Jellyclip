<p align="center"><img src="docs/icon.png" alt="JellyClip" width="200"></p>

<p align="center"><b>English</b> · <a href="README.it.md">Italiano</a></p>

# JellyClip – temporary clips from the Jellyfin player

A plugin for Jellyfin **12.4.x** that lets you clip what you are watching, as you watch it.

The plugin speaks the language you have set in Jellyfin: **English, Italian, Spanish, French, German or Portuguese**. Any other language falls back to English (see [Languages](#languages)).

## Installation

1. In Jellyfin, open **Dashboard → Plugins → Manage Repositories** and add a repository named `JellyClip` with this address:

   ```
   https://github.com/exp018/Jellyclip/releases/latest/download/manifest.json
   ```
2. Back in **Plugins**, choose **Available**, open **JellyClip** and install it.
3. Restart Jellyfin, then reload the page in your browser.

Jellyfin installs new versions by itself with its scheduled plugin update task; restart the server to start using them.

**Already installed by hand?** Delete the old `JellyClip_<version>` folder from the plugins folder, then install from the repository.

<details>
<summary>Manual installation</summary>

1. Download `JellyClip_<version>.zip` from the **Releases** page and extract its files (`Jellyfin.Plugin.JellyClip.dll`, `meta.json`, `jellyclip.png`) into a folder named `JellyClip_<version>` inside the plugins folder. This is usually `/config/plugins/`, or `/config/data/plugins/` on some setups (the path is shown in the Jellyfin log at startup). Delete the previous version's folder first.
2. Restart Jellyfin (from the Dashboard, or with `docker restart <container>`).
3. In Dashboard → Plugins, **JellyClip** should be listed as *Active*. Reload the page in your browser.

</details>

No web client files are modified: the plugin adds its script to `index.html` as it is served.

## How it works

While a movie or episode is playing in the web client, the player bar shows three extra buttons:

- **✂ Record** (or the **C** key): press to start, and a **● REC 0:00** badge appears; press again (or click the badge) to stop.
- **⟲ 30 Save the last seconds**: clips what you have just watched, without having pressed REC first. Choose the length (10–120 s) in the **My clips** panel.
- **My clips**: your clips, with the progress of those being created. Tap the thumbnail to watch a clip without downloading it; then **Download**, **Share** (on phones) and **Delete**.

The file you download is yours to keep. The copy on the server is deleted **10 minutes** after it is created.

## Trimming before the clip is created

After you stop recording or save the last seconds, the **Trim the clip** window opens:

- the first and last frame, each with **−5 −1 +1 +5** second buttons;
- **▶ Preview**: watch the selected part before creating the clip. It is low resolution, has no subtitles and shows at most the first 60 seconds; the film pauses in the meantime;
- **Format**: full-quality MP4, video **≤ 8 MB** (Discord), **≤ 16 MB** (WhatsApp), **≤ 25 MB**, or **animated GIF** (up to 20 s, no sound);
- **Subtitles burned into the video**: the track you are using in the player is preselected; you can pick another one or none;
- **Don't ask again**: creates clips straight away with the same options. To bring the window back, tick **Trim before creating** in the panel.

Your browser remembers the format, subtitle and length choices, and the remote page uses them too.

## Remote page: clips from TVs and native apps

TV apps (Android TV, Fire TV) and the Android app use a native player, where the buttons cannot appear. For those, use the **remote page**:

- open `https://<your-server>/JellyClip/Remote` in your phone's browser (or tap the ✂ icon next to the search icon in the web client);
- the first time, sign in to Jellyfin from that browser: the page uses the same login;
- devices currently playing something with your account are listed: press **REC** / **STOP**, or **⟲ last 30 s**;
- the same trim window opens, then you can download or share the clip from your phone.

It is worth adding the page to your phone's home screen. The position is estimated from the updates sent by the TV app, so the start and end can be off by a second or two. Use the trim window to correct them.

## Sharing

In phone browsers that support file sharing (such as Chrome and Safari), **Share** opens the share menu with the file already attached (WhatsApp, Telegram and so on). The file is prepared first: if the button changes to **Tap to share**, tap it again. Where the button does not appear, download the clip instead.

## Settings (Dashboard → Plugins → JellyClip)

| Option | Default |
|---|---|
| How long clips are kept | 10 min |
| Maximum recording length (stops by itself) | 300 s |
| Maximum active clips per user | 5 |
| Maximum simultaneous encodes | 2 |
| Maximum video height (0 = original) | 1080 |
| CRF quality | 23 |
| x264 preset | veryfast |
| Use Jellyfin's hardware acceleration | on |
| Convert HDR to SDR | on |
| Allow burned-in subtitles | on |
| Maximum GIF length | 20 s |
| Users who can create clips | everyone |
| Only users allowed to download media | off |
| GIF width | 480 px |
| GIF frames per second | 12 |
| Copy streams without re-encoding | off |
| Add the button to the web client automatically | on |
| Write diagnostics to the Jellyfin log | on |

## Languages

The player buttons, trim window, remote page, settings page and error messages follow the display language each user picks in Jellyfin (user menu → Settings → Display). If it is set to Auto, the browser's language is used. The remote page uses the same setting; if it is opened in a browser where no language was chosen, it uses the language of the Jellyfin page it was opened from.

Log messages are always in English.

**Adding or improving a translation:** texts are in [`Jellyfin.Plugin.JellyClip/Web/lang`](Jellyfin.Plugin.JellyClip/Web/lang), one JSON file per language. Copy `en.json`, name it after the language code (for example `nl.json`), translate the values and build: no code changes are needed. Keep the `{0}` and `{1}` placeholders. Languages written right to left can add `"_dir": "rtl"`. The translations were written with AI and have not been checked by native speakers, so corrections are welcome.

## Notes

- Video clips are MP4 with H.264 video and stereo AAC audio, so they play almost anywhere. They use the audio track you are listening to.
- **Hardware acceleration**: the plugin uses the encoder set in Jellyfin's transcoding settings (Intel QSV, VA-API, NVENC, AMF, VideoToolbox). If it fails, the clip is created with x264 instead: the list shows "x264 (fallback)" and the Jellyfin log gives the reason. GIFs always use the CPU.
- **HDR**: HDR10 and HLG content is converted to SDR. Dolby Vision without an HDR10 layer (profile 5) may have wrong colours.
- **Subtitles**: text subtitles (SRT, ASS, embedded or external) and embedded image subtitles (PGS, DVD) can be burned in. External image subtitles cannot. Image subtitles have not been tested with real files yet.
- The "≤ N MB" formats keep normal quality and lower the bitrate only as much as needed to stay under the limit.
- Clips survive a Jellyfin restart. A clip being created during the restart is marked as interrupted.
- Only the person who created a clip (or an administrator) can download it. The download button creates a temporary link valid for 5 minutes, which works for anyone who has it during that time.
- Recording is cancelled if you switch to something else or close the player.
- Clips are stored in Jellyfin's cache folder (`<cache>/jellyclip`).
- **Diagnostics**: the script writes a few "JellyClip client" lines to the Jellyfin log each time it starts (at most 60 per minute). It can be turned off in the settings.
- **Permissions**: users who cannot create clips do not see the buttons, and the server refuses their requests. A change applies once the page is reloaded. Clips they had already created stay available until they expire.
- The Jellyfin log shows which user creates each clip.

## API

- `POST /JellyClip/Clips`, body `{ ItemId, MediaSourceId?, AudioStreamIndex?, SubtitleStreamIndex?, StartSeconds, EndSeconds, Format? (mp4|small|gif), TargetSizeMb? }`
- `GET /JellyClip/Clips`: the user's clips
- `GET /JellyClip/Clips/{id}`: downloads the clip file (owner or administrator only)
- `GET /JellyClip/Clips/{id}/Thumbnail`: JPEG thumbnail
- `POST /JellyClip/Clips/{id}/DownloadTicket`: temporary download link (5 minutes) → `{ Url }`
- `GET /JellyClip/Download/{ticket}/{fileName}`: downloads through the temporary link
- `DELETE /JellyClip/Clips/{id}`
- `GET /JellyClip/Items/{itemId}/Info`: runtime, HDR and available subtitle tracks
- `GET /JellyClip/Items/{itemId}/Frame?t=seconds`: JPEG frame (for trimming)
- `GET /JellyClip/Items/{itemId}/Preview?start=&end=`: small MP4 of the selected part (first 60 seconds)
- `GET /JellyClip/Remote`: the remote page
- `GET /JellyClip/Remote/Sessions`: the user's playing devices, with estimated position and REC state
- `POST /JellyClip/Remote/Sessions/{sessionId}/Start` · `/Stop` · `/Cancel` · `/Last?seconds=30` (Stop and Last return a draft to confirm with `POST /JellyClip/Clips`)

All calls require authentication, except ticket downloads, the remote page, the icon, the scripts and diagnostics (`ClientLog`). Errors are returned as `{ Error, ErrorCode, ErrorArgs }`: `Error` is in English, and `ErrorCode` is the key of the translated text.

## Building

Only Docker is needed. From the repository folder, in PowerShell:

```powershell
docker run --rm -v "${PWD}\Jellyfin.Plugin.JellyClip:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet publish -c Release -o /src/bin/publish
```

The result is in `Jellyfin.Plugin.JellyClip/bin/publish`.

## Publishing a new version

1. Update the version number in `Jellyfin.Plugin.JellyClip.csproj` and `meta.json` (along with `changelog`).
2. Create and push a tag with the same number, for example `v1.4.0.0`: GitHub Actions builds the plugin and publishes the zip and the updated catalog (`manifest.json`) under Releases. Jellyfin servers that use the repository then find the new version by themselves.

## Made with Claude

JellyClip was developed with [Claude](https://claude.com/claude-code), Anthropic's AI assistant, which wrote most of the code, translations and documentation. Ideas, direction and testing on real devices are by the repository owner.

## Licence

JellyClip is released under the [GNU GPL v3](LICENSE).
