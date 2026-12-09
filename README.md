<p align="right"><b>English</b> · <a href="README.fr.md">Français</a></p>

<p align="center">
  <img src="docs/icon.png" width="128" height="128" alt="BetterMusique icon">
</p>

<h1 align="center">BetterMusique</h1>

<p align="center"><b>The music player that reads your folder live — on Mac and Windows.</b></p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest"><img src="https://img.shields.io/github/v/release/overclocker972/BetterMusique?label=version&color=8a4fff" alt="Version"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/macOS-26%2B-black?logo=apple" alt="macOS 26+">
  <img src="https://img.shields.io/badge/Apple%20Silicon%20%2B%20Intel-universal-blue" alt="Universal">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4?logo=windows" alt="Windows 10 | 11">
</p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Download%20for%20Mac-.dmg-ff2d55?style=for-the-badge" alt="Download BetterMusique for Mac" height="44">
  </a>
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Download%20for%20Windows-Setup.exe-0078d4?style=for-the-badge" alt="Download BetterMusique for Windows" height="44">
  </a>
</p>

<p align="center">
  <img src="docs/screenshots/home.png" alt="BetterMusique home screen" width="820">
</p>

**BetterMusique** is a native music player for macOS, with a Liquid Glass design inspired by Apple Music, that plays a music folder on your Mac directly. Unlike Apple Music, it detects every new file added to the folder in real time — no manual import. It is designed to work hand in hand with [Downtify](#-using-bettermusique-with-downtify).

**New in 1.4 (Windows): your music as an animated wallpaper**, plus fixed crossfades, lyrics and animations ([details](#-whats-new-in-14-windows-animated-wallpaper-and-playback-fixes)). BetterMusique has been available for Mac and for Windows 10 and 11 since 1.3 ([details](#-whats-new-in-13-bettermusique-for-windows)).

---

## 📖 Contents

- [How it works](#-how-it-works)
- [What's new in 1.4 (Windows): animated wallpaper and playback fixes](#-whats-new-in-14-windows-animated-wallpaper-and-playback-fixes)
- [What's new in 1.3: BetterMusique for Windows](#-whats-new-in-13-bettermusique-for-windows)
- [What's new in 1.2: search online](#-whats-new-in-12-search-online)
- [What's new in 1.1](#-whats-new-in-11)
- [Why BetterMusique?](#-why-bettermusique)
- [Frequent updates](#-frequent-updates)
- [Installation](#-installation)
- [Using BetterMusique with Downtify](#-using-bettermusique-with-downtify)
- [Lock screen & screen saver](#-lock-screen--screen-saver)
- [Build from source](#️-build-from-source)
- [Contributing & reporting a bug](#-contributing--reporting-a-bug)
- [License](#-license)

---

## 🎧 How it works

1. **Pick your music folder** on first launch (for example `Documents ▸ Musique`).
2. BetterMusique **scans the whole folder** — even loose files in sub-folders — and reads titles, artists, albums, artwork and lyrics **directly from the files**.
3. It **keeps watching the folder**: every new song shows up automatically, within seconds.
4. New songs land in **Général**, your inbox. As soon as you put a song into a playlist, it leaves Général.
5. Your **playlists are saved automatically** and come back every time you open the app.
6. Click the **mini-player bubble** to open the **full-screen player**: **synced lyrics** that scroll with the music, over the background of your choice (animated gradient, turntable, music video or animated artwork).
7. Everything is adjustable in **BetterMusique ▸ Settings… (⌘,)**: equalizer, Liquid Glass intensity, player background, screen saver…

<p align="center">
  <img src="docs/screenshots/general.png" alt="Général, the inbox for new songs" width="410">
  <img src="docs/screenshots/playlist.png" alt="A playlist" width="410">
</p>

<p align="center">
  <img src="docs/screenshots/player.png" alt="Full-screen player with synced lyrics" width="820">
</p>

<sub>Screenshots taken with a demo library: fictional artists, generated artwork and original lyrics. The interface is in French for now.</sub>

## 🆕 What's new in 1.4 (Windows): animated wallpaper and playback fixes

- 🖼️ **Animated wallpaper** (optional, off by default): in **Settings ▸ Appearance**, turn on “Mettre la musique en fond d'écran”. While BetterMusique is open (even minimized to the notification area), the song playing becomes your desktop background, behind the icons: **animated artwork**, **animated gradient** or **turntable**, with the title and artist. It changes with a crossfade at each song, freezes when paused or when a window fills the screen, and your Windows wallpaper comes back untouched when you quit (it is never modified).
- 🔊 **Crossfades rebuilt**: BetterMusique now mixes the sound itself (smooth fades, truly gapless transitions, no more volume jumps or clicks).
- 🎤 **Lyrics in sync**, scrolling smoothly.
- ✨ **Animations fixed**: the full-screen player fades in and out, backgrounds no longer jump, smooth animated artwork.

## 🆕 What's new in 1.3: BetterMusique for Windows

The same app, now on **Windows 10 (version 1809 or later) and Windows 11**, 64-bit. Same pages, same player, same settings, same files: a playlist file made on a Mac can be copied to a PC and the other way round.

- 🏠 Home, **Général**, library (songs / albums / artists), album and artist pages, playlists, search, **Search online** — with the same wording and the same behaviour.
- 🎤 Full-screen player with **synced lyrics** and the **4 backgrounds** (animated gradient, turntable, music video, animated artwork), 10-band **equalizer**, crossfade, volume normalization, gapless playback.
- 🫧 The **glass** look uses Windows 11's Mica effect, with the same “Transparent → Opaque” slider.
- ⌨️ The same shortcuts, with **Ctrl** instead of ⌘ (Space, Ctrl+→ / Ctrl+←, Ctrl+P, Ctrl+N, Ctrl+F, Ctrl+L, Ctrl+Alt+E…), plus the keyboard **media keys**.
- 🔒 **Windows media controls**: title, artist and artwork in the volume panel and on the **lock screen**.
- 🌙 **BetterMusique screen saver** for Windows (turntable, synced lyrics or animation; clock and last artwork when idle).
- 🔔 Closing the window keeps the music playing, with an icon in the **notification area** (like the Dock on a Mac) — optional.
- ✋ Not on Windows: Apple Intelligence (Search online ranks results on its own).

The Windows version is written in C# (.NET 10, [Avalonia](https://avaloniaui.net)) and plays audio with [LibVLC](https://www.videolan.org/vlc/libvlc.html), included in the installer: nothing else to install.

## 🆕 What's new in 1.2: search online

A song you don't have yet? Open **Search online** in the sidebar (or click **Search online** under the library search results) and type its title.

- 🌐 BetterMusique searches **YouTube**, with **SoundCloud** as a backup, in the background with [yt-dlp](https://github.com/yt-dlp/yt-dlp).
- 🧠 Results are **ranked automatically** (duration, “live / remix / sped up / documentary…” words, official or “- Topic” channel, popularity). When it hesitates, **Apple Intelligence** (the on-device model, offline) picks the right one — it only picks, the tags always come from the site.
- ⬇️ One click downloads the song **into your music folder**, organized like Downtify: `Artist/Album/Artist - Title.m4a` with tags, embedded artwork, `cover.jpg` and **synced lyrics** (`.lrc` from [LRCLIB](https://lrclib.net)). It shows up in Général like any new song.
- 🔁 If a source refuses (DRM-protected SoundCloud track, removed video…), the same song is looked up on the other site automatically.
- ⚙️ **Settings ▸ Library ▸ Search online**: Apple Intelligence on/off, download the best result directly, lyrics, **M4A** (no re-encoding) or **MP3**, and a check of the required tools.

**Requirement:** install the tools once with [Homebrew](https://brew.sh): `brew install yt-dlp ffmpeg` (Node.js, if installed, is used as yt-dlp's JavaScript engine). Apple Intelligence is optional.

> ⚖️ For personal use only: please respect artists' rights and the laws of your country.

## 🆕 What's new in 1.1

- ⚙️ **Settings window (⌘,)** in Liquid Glass with 7 tabs: General, Appearance, Audio, Player, Library, Lock Screen, About. Every setting applies instantly.
- 🫧 **Liquid Glass intensity**: a slider from “Transparent” to “Opaque” for all the glass in the app, with a live preview.
- 🎚️ **10-band equalizer** (32 Hz → 16 kHz, ±12 dB) + preamp, **16 presets** (Bass Boost, Vocal, Rock, Hip-Hop/Rap, Electro, Hardtek/Techno, Night, Headphones…) and **your own presets**. Quick access from the player (⌥⌘E). Changes are instant, without gaps or clicks.
- 🔀 **Crossfade** (0–12 s, optionally not between songs of the same album) and **volume normalization** — gapless playback is kept.
- 🖼️ **4 full-screen player backgrounds**: animated gradient, **turntable** (a spinning record with the artwork as its label, a tonearm that lowers and lifts), Downtify **music video** (muted, synced with the music) and **animated artwork** (slow “Ken Burns” zoom that breathes with the music). Lyrics can be hidden and resized.
- 🌙 **“BetterMusique” screen saver**: turntable, synced lyrics or animation, updated live; a clock and the last artwork when nothing is playing.

<p align="center">
  <img src="docs/screenshots/player-turntable.png" alt="Full-screen player: turntable" width="410">
  <img src="docs/screenshots/player-clip.png" alt="Full-screen player: music video background" width="410">
</p>
<p align="center">
  <img src="docs/screenshots/settings-equalizer.png" alt="Settings ▸ Audio: 10-band equalizer" width="410">
  <img src="docs/screenshots/settings-glass.png" alt="Settings ▸ Appearance: Liquid Glass intensity" width="410">
</p>
<p align="center">
  <img src="docs/screenshots/player-artwork.png" alt="Full-screen player: animated artwork" width="410">
  <img src="docs/screenshots/screensaver.png" alt="BetterMusique screen saver" width="410">
</p>

## ✨ Why BetterMusique?

- ⚡ **Real-time** folder updates (Apple Music doesn't do that)
- 🌐 **Search online** and download a song straight into your folder, tagged, with artwork and lyrics
- 📥 **Général**: an inbox to easily sort new songs
- 🏠 **Home** with your playlists as large cards, like Spotify or Deezer
- 🎤 **Synced lyrics** that scroll (`.lrc` files or embedded lyrics)
- 🎨 Full-screen player with **4 backgrounds**: animated gradient, turntable, music video, animated artwork
- 🎚️ **10-band equalizer** with presets, **crossfade**, **volume normalization**
- 🌙 **Screen saver** that shows what's playing when the Mac is idle or locked
- 🫧 Native **Liquid Glass** design for macOS 26, with a glass intensity slider
- 🔒 **Local first**: no account, no ads, no tracking — the Internet is only used when you search online; your files are never modified or moved
- 🎵 Formats: **MP3, M4A, FLAC, OGG, Opus** (plus AAC, ALAC, WAV, AIFF)
- ⌨️ Keyboard media keys, Control Center and lock screen (high-quality artwork), shortcuts (Space, ⌘→ / ⌘←, ⌘P, ⌘N, ⌘L, ⌘F, ⌥⌘E…)
- 🆓 **Free and open source** (MIT)

## 🔄 Frequent updates

BetterMusique is **actively developed and updated regularly**, with new features and fixes.

- 🔔 **Get notified of new versions**: at the top of this page, click **Watch → Custom → Releases → Apply**.
- 📝 See what changed in each version: [`CHANGELOG.md`](CHANGELOG.md).
- 💬 Ideas and feedback are very welcome in the [Issues](https://github.com/overclocker972/BetterMusique/issues)!

## 📦 Installation

### 🍎 Mac

**Requirements:** macOS 26 (Tahoe) or later — Apple Silicon or Intel Mac.

1. Download **`BetterMusique-x.y.z.dmg`** from the [latest release](https://github.com/overclocker972/BetterMusique/releases/latest).
2. Open the `.dmg` and **drag BetterMusique into the Applications folder**.
3. Eject the `.dmg`, then open BetterMusique from Applications.

### First launch: the “unidentified developer” warning

The first time, macOS will probably say that BetterMusique **can't be opened because Apple cannot verify it**. That's normal: the app is **not notarised by Apple** (that requires a paid Apple developer account). The code is public and anyone can check it here.

To open it anyway (only once):

1. Try to open BetterMusique, then click **Done** (or **OK**) in the warning.
2. Open **System Settings → Privacy & Security**.
3. Scroll down: next to the message about BetterMusique, click **Open Anyway**, then confirm with your password or Touch ID.

After that, BetterMusique opens normally, like any other app.

> 💡 You can check the download if you like: the SHA-256 checksum is listed in each release. In Terminal: `shasum -a 256 ~/Downloads/BetterMusique-*.dmg`

### 🪟 Windows

**Requirements:** Windows 10 (version 1809 or later) or Windows 11, 64-bit. No administrator rights needed.

1. Download **`BetterMusique-x.y.z-Setup.exe`** from the [latest release](https://github.com/overclocker972/BetterMusique/releases/latest).
2. Open it and follow the steps (BetterMusique is installed for your account only, in `AppData\Local\Programs`).
3. Open BetterMusique from the Start menu.

Prefer not to install anything? Download **`BetterMusique-x.y.z-windows-x64.zip`**, unzip it anywhere and open `BetterMusique.exe` (portable version).

**First launch: “Windows protected your PC”.** The app is not signed with a paid certificate, so SmartScreen may show this message. Click **More info**, then **Run anyway** (only once). The code is public and anyone can check it here.

> 💡 To check the download, in PowerShell: `Get-FileHash ~\Downloads\BetterMusique-*-Setup.exe` and compare with the `.sha256` file of the release.

Your playlists and settings are kept in `%APPDATA%\BetterMusique` (uninstalling never deletes them).

## 🔗 Using BetterMusique with Downtify

**[Downtify](https://github.com/henriquesebastiao/downtify)** is a free, open-source, self-hosted music downloader. You paste a Spotify, YouTube Music, Deezer or SoundCloud link, and it fetches the songs properly tagged (artwork, artists, album, lyrics). Documentation: <https://downtify.henriquesebastiao.com/>

> ℹ️ BetterMusique is **not affiliated** with the Downtify project.

The idea is simple: Downtify downloads into a folder, BetterMusique watches that same folder.

```
Spotify / YouTube link  →  Downtify  →  ~/Documents/Musique  →  BetterMusique
```

### Step 1 — Install Docker Desktop

Download [Docker Desktop](https://www.docker.com/products/docker-desktop/) and pick the **Apple Silicon** or **Intel** version depending on your Mac ( → About This Mac). Install it and open it once.

### Step 2 — Start Downtify

Open **Terminal** and paste this command. It points Downtify to the same folder as BetterMusique:

```bash
docker run -d -p 8000:8000 --name downtify \
  -v ~/Documents/Musique:/downloads \
  -v downtify_data:/data \
  --restart unless-stopped \
  ghcr.io/henriquesebastiao/downtify
```

> 💡 If port 8000 is already in use, replace `-p 8000:8000` with `-p 8001:8000` and open `localhost:8001` instead.

### Step 3 — Log in

Open <http://localhost:8000> and log in with `admin` / `downtify`. Then **change the password** in **Settings → General**.

### Step 4 — Recommended settings in Downtify

- Format: **MP3 or M4A** (best compatibility).
- Keep **“Organize by artist/album”** enabled.
- Keep **lyrics** enabled (`.lrc` files) to get synced lyrics in BetterMusique.
- 🎬 **Music videos** (optional): in **Settings → Downloads & files → Music videos**, enable music video downloads in **MP4** format. Downtify saves the video next to the song as `<song file name>-video.mp4`.

### Step 5 — Download

Paste a link to a **song, album or playlist**. If a song can't be found, paste a YouTube/SoundCloud link yourself in the field provided and click **“Use this link”**, or enable SoundCloud in **Settings → Audio sources**.

### Step 6 — In BetterMusique

- On first launch, choose **`~/Documents/Musique`** (Documents ▸ Musique).
- Songs appear **automatically in Général** as soon as they're downloaded.
- Downtify playlists (`.m3u` files) are **imported automatically** as BetterMusique playlists (the `.m3u` files themselves are never modified).
- **Music videos** (`…-video.mp4`, or `.mov` / `.m4v`) are never added as songs: choose the **Music video** background in **Settings ▸ Player** to see them full screen behind the lyrics, muted and synced with the music. When a song has no video, BetterMusique uses the fallback background of your choice.

## 🌙 Lock screen & screen saver

An app cannot draw on the macOS (or Windows) lock screen itself. So BetterMusique does two things:

- It sends macOS **complete “Now Playing” information** (title, artist, album, high-quality artwork, progress): the lock screen and Control Center player show it automatically.
- It ships a **“BetterMusique” screen saver** that shows the music full screen (turntable, synced lyrics or animation) when the Mac is idle or locked.

To use it:

1. **Settings ▸ Lock Screen** (Écran verrouillé): pick a mode, then click **Installer l'économiseur d'écran** (Install the screen saver).
2. **System Settings ▸ Screen Saver**: choose **BetterMusique** (under “Other”).
3. **System Settings ▸ Lock Screen**: “Start Screen Saver when inactive” + “Require password after screen saver begins”.

**On Windows:** the Windows media controls (volume panel, lock screen) show what's playing automatically. For the screen saver, open **Settings ▸ Lock Screen** and click **Choisir l'économiseur d'écran** (Choose the screen saver), then set the delay in the Windows screen saver settings (button just next to it) and tick “On resume, display logon screen”.

<p align="center">
  <img src="docs/screenshots/screensaver-lyrics.png" alt="Screen saver: synced lyrics" width="820">
</p>

> ⚖️ Everyone is responsible for respecting copyright and the laws of their country regarding downloading content.

## 🛠️ Build from source

### Mac

Requirements: macOS 26+, and **Xcode 26** or the **Command Line Tools** with the macOS 26 SDK (`xcode-select --install`).

```bash
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique

./scripts/test.sh        # unit tests (data in a temporary folder, no network)
./scripts/make-dmg.sh    # universal app (arm64 + x86_64) + build/BetterMusique-<version>.dmg
open build/BetterMusique.app
```

Other scripts:

| Script | What it does |
|---|---|
| `scripts/build.sh` | tests → Release build → **installs into /Applications** (`--no-install` to only build, `--no-tests` to skip tests) |
| `scripts/dev-build.sh` | quick `swift build` (debug or release) |
| `scripts/make-dmg.sh [version]` | universal app, ad-hoc signature, drag-to-Applications `.dmg` and its SHA-256 |
| `scripts/make-demo-library.swift <folder>` | generates a royalty-free demo library (fictional songs, artwork, lyrics, playlists, two music videos) |
| `scripts/build_saver.sh <folder> [universal]` | builds the `BetterMusique.saver` screen saver (bundled in the app automatically) |

**Try it without touching your own data:** two environment variables isolate the app completely.

```bash
swift scripts/make-demo-library.swift /tmp/bm-demo
BM_MUSIC_DIR=/tmp/bm-demo BM_SUPPORT_DIR=$(mktemp -d) build/BetterMusique.app/Contents/MacOS/BetterMusique
```

- `BM_MUSIC_DIR` — music folder to use (never remembered).
- `BM_SUPPORT_DIR` — where playlists, settings, cache and backups go (normally `~/Library/Application Support/BetterMusique/`).
- `BM_MUTE=1` — no sound (tests, demos).

Real end-to-end test of “Search online” (network, yt-dlp, Apple Intelligence; the file goes to a temporary folder):

```bash
BM_ONLINE_LIVE=1 BM_ONLINE_QUERY="title artist" ./scripts/test.sh --filter OnlineLiveTests
```

**Project layout:** `Sources/BetterMusique/Models` (tracks, albums, playlists) · `Services` (scanner + FSEvents, cache, artwork, LRC lyrics, playlists + backups, Downtify import, AVAudioEngine player + equalizer, settings, online search: `OnlineSearch`, `OnlineDownloader`, `OnlineMusicStore`, `AIResultPicker`) · `Views` (SwiftUI interface) · `Shared` (turntable and animated backgrounds, shared with the screen saver) · `ScreenSaver` (screen saver) · `Tests/BetterMusiqueTests` (unit tests). `project.yml` can generate an Xcode project with [XcodeGen](https://github.com/yonaskolb/XcodeGen).

### Windows

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

```powershell
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique\windows

dotnet test tests\BetterMusique.Tests          # unit tests (temporary folders, no network)
dotnet run --project src\BetterMusique          # run the app
.\scripts\package.ps1 -Version 1.4.0            # installer + portable .zip in windows\artifacts
```

The same variables isolate the app from your own data: `BM_MUSIC_DIR`, `BM_SUPPORT_DIR` (normally `%APPDATA%\BetterMusique`), `BM_MUTE=1`. A fictional demo library: `dotnet run --project tools\BetterMusique.DemoLibrary -- C:\Temp\bm-demo`.

**Layout:** `windows/src/BetterMusique.Core` (library, playlists, Downtify, lyrics, player, online search — no interface) · `BetterMusique.Visuals` (animated backgrounds, turntable) · `BetterMusique` (Avalonia interface, LibVLC, Windows media controls, notification area) · `BetterMusique.ScreenSaver` (`BetterMusique.scr`) · `installer` (Inno Setup) · `tests`. Each push is built and checked on a real Windows machine by GitHub Actions (`.github/workflows/windows.yml`): tests, installer, playback self-test, screenshots.

## 🤝 Contributing & reporting a bug

Contributions are welcome!

- 🐞 Found a bug? [Open an issue](https://github.com/overclocker972/BetterMusique/issues/new/choose) with the **Bug report** template.
- 💡 Have an idea? Use the **Idea** template.
- 🔧 Want to code? Fork the repo, create a branch, run `./scripts/test.sh`, then open a Pull Request.

## 📄 License

BetterMusique is released under the [MIT License](LICENSE) — free to use, modify and share.
