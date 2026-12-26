<p align="center">
  <img src="Assets/logo.png" width="120" alt="Husnexa logo">
</p>

<h1 align="center">Husnexa - Media Compression Suite</h1>

<p align="center">
  Make videos, images and audio smaller while keeping them looking and sounding the same.<br>
  Windows 10 / 11 · by M. Husnan
</p>

<p align="center">
  <a href="https://github.com/Husnexa/Husnexa-Media-Compression-Suite/releases/latest"><b>Download the latest installer</b></a>
</p>

![Husnexa after compressing a video, a photo and a voice memo, with the output settings on the right](docs/screenshots/compress-light.png)

![Media Compression Suite demo](docs/screenshots/demo.gif)

---

## What it does

Drop in files or a whole folder, pick a target, press **Compress all**. Each file uses the settings for its type, and the queue shows the size before and after.

| File type | What you get |
|---|---|
| **Video** | H.264, H.265 (HEVC), VP9, AV1. Default CRF 18 — no visible difference from the original. The original audio is copied untouched when the new file type can hold it (AAC, MP3, AC-3, ALAC); otherwise it becomes high-quality AAC or Opus. HDR and 10-bit videos stay HDR / 10-bit. Uses an NVIDIA, AMD or Intel graphics card when there is one. |
| **Images** | WebP, lossless WebP (pixel-identical), JPEG or PNG, with a quality slider and a maximum size. Camera and GPS details are removed. |
| **Audio** | Lossless by default: WAV / FLAC become FLAC — about half the size, bit-for-bit the same sound (32-bit float recordings are rounded to 24 bits). Or MP3, AAC, Opus at a bitrate you choose. |
| **Quick sizes** | One click for WhatsApp (16 MB), Discord (10 MB), Email (25 MB), Instagram (1080p) or YouTube (high quality). |

Also:

- A size estimate on each file before you start. If a new copy would come out bigger, the original is kept.
- Trim: keep only part of a video or audio file.
- If a file fails, the reason is shown on its card, with **Retry**.
- History of everything you compressed, with the total space saved.
- "Compress with Husnexa" in Explorer's right-click menu (switch it on in the app).
- Windows notification when a batch finishes.
- Saved presets, live FFmpeg command preview and log.
- Dark and light theme, or follow Windows. Works from the keyboard (Ctrl+Up / Ctrl+Down moves a file in the queue) and with a screen reader.
- Update check: when a newer release is published here, the app shows **Update now** in the sidebar and installs it, after checking the download against the checksum on GitHub. Files being compressed are finished first. It only asks GitHub for the newest version number, and you can switch it off in the settings.

---

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/image-settings.png" alt="Image settings: format, quality and maximum size"></td>
    <td width="50%"><img src="docs/screenshots/audio-settings.png" alt="Audio settings with the lossless option"></td>
  </tr>
  <tr>
    <td align="center">Image settings</td>
    <td align="center">Audio settings (lossless)</td>
  </tr>
  <tr>
    <td colspan="2" align="center"><img src="docs/screenshots/presets.png" width="50%" alt="Presets panel with built-in presets"><br>Presets</td>
  </tr>
</table>

---

## Install

1. Download `Husnexa-Media-Compression-Suite-Setup-<version>.exe` from [Releases](https://github.com/Husnexa/Husnexa-Media-Compression-Suite/releases/latest).
2. Run it. It asks whether to install just for you (no admin prompt) or for all users.
3. The installer is not code-signed, so Windows SmartScreen may say "unknown publisher": click **More info → Run anyway**.

FFmpeg is built in; nothing else needs installing. Your settings, presets and history live in `%APPDATA%\Husnexa\` and are kept if you uninstall.

Silent install:

```cmd
"Husnexa-Media-Compression-Suite-Setup-<version>.exe" /VERYSILENT /NORESTART
```

---

## Build from source

Requirements: Windows 10/11 64-bit, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and [Inno Setup 6.3+](https://jrsoftware.org/isdl.php) for the installer.

Run once to download the tools that ship with the app (FFmpeg, FFprobe, MediaInfo; fixed versions, checksums verified):

```powershell
.\scripts\get-tools.ps1
```

Then:

| Command | What it does |
|---|---|
| `.\scripts\run-dev.ps1` | Run from source (debug) |
| `.\scripts\build.ps1` | One self-contained `publish\Husnexa\Husnexa - Media Compression Suite.exe` — no .NET needed on the target PC |
| `.\scripts\build.ps1 -Installer` | Also builds the installer in `dist\` |

Every push to `main` is built by GitHub Actions; a `v*` tag also produces a release if there isn't one yet.

### Where things are

```
Core/          Pure logic, no UI or processes: media types, encode profile, FFmpeg
               argument lists (VideoPlan, image and audio commands), size forecast
Engine/        Runs the outside tools: FFmpeg runner (live progress), FFprobe reader,
               MediaInfo reader, graphics-card scout, tool unpacking
Models/        Queue item, presets, detail rows
ViewModels/    MainViewModel (queue, history, startup) and SettingsViewModel (all options)
Views/         Sidebar, Compress, History, Settings and the main window
Services/      History, theme, Explorer menu, notifications, single-window handling
Themes/        Palette.Dark / Palette.Light (colours) and Controls (shared styles)
scripts/       Tool download, build and installer scripts
installer/     Husnexa.iss (Inno Setup)
docs/          Screenshots
```

---

## Support

Questions, problems or ideas: email **[support@husnexa.pk](mailto:support@husnexa.pk)** or [open an issue](https://github.com/Husnexa/Husnexa-Media-Compression-Suite/issues).

Website: **[husnexa.pk/apps/media-compression-suite](https://husnexa.pk/apps/media-compression-suite/)**

## License

Husnexa is released under the [MIT License](LICENSE) — © 2026 M. Husnan.

FFmpeg (GPL) and MediaInfo (BSD) are included with their own licences — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which is also installed next to the app together with the [GPL text](LICENSE.GPLv3.txt).
