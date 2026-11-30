<p align="right"><b>English</b> · <a href="README.fr.md">Français</a></p>

<p align="center">
  <img src="docs/icon.png" width="128" height="128" alt="BetterMusique icon">
</p>

<h1 align="center">BetterMusique</h1>

<p align="center"><b>The Mac music player that reads your folder live.</b></p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest"><img src="https://img.shields.io/github/v/release/overclocker972/BetterMusique?label=version&color=8a4fff" alt="Version"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/macOS-26%2B-black?logo=apple" alt="macOS 26+">
  <img src="https://img.shields.io/badge/Apple%20Silicon%20%2B%20Intel-universal-blue" alt="Universal">
</p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Download%20for%20Mac-.dmg-ff2d55?style=for-the-badge" alt="Download BetterMusique" height="44">
  </a>
</p>

<p align="center">
  <img src="docs/screenshots/home.png" alt="BetterMusique home screen" width="820">
</p>

**BetterMusique** is a native music player for macOS, with a Liquid Glass design inspired by Apple Music, that plays a music folder on your Mac directly. Unlike Apple Music, it detects every new file added to the folder in real time — no manual import. It is designed to work hand in hand with [Downtify](#-using-bettermusique-with-downtify).

---

## 📖 Contents

- [How it works](#-how-it-works)
- [Why BetterMusique?](#-why-bettermusique)
- [Frequent updates](#-frequent-updates)
- [Installation](#-installation)
- [Using BetterMusique with Downtify](#-using-bettermusique-with-downtify)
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
6. Click the **mini-player bubble** to open the **full-screen player**: an animated gradient in the colours of the artwork, and **synced lyrics** that scroll with the music.

<p align="center">
  <img src="docs/screenshots/general.png" alt="Général, the inbox for new songs" width="410">
  <img src="docs/screenshots/playlist.png" alt="A playlist" width="410">
</p>

<p align="center">
  <img src="docs/screenshots/player.png" alt="Full-screen player with synced lyrics" width="820">
</p>

<sub>Screenshots taken with a demo library: fictional artists, generated artwork and original lyrics. The interface is in French for now.</sub>

## ✨ Why BetterMusique?

- ⚡ **Real-time** folder updates (Apple Music doesn't do that)
- 📥 **Général**: an inbox to easily sort new songs
- 🏠 **Home** with your playlists as large cards, like Spotify or Deezer
- 🎤 **Synced lyrics** that scroll (`.lrc` files or embedded lyrics)
- 🎨 Full-screen player with an **animated gradient** in the album's colours
- 🫧 Native **Liquid Glass** design for macOS 26
- 🔒 **100 % local**: no account, no ads, no data sent to the Internet — your files are never modified or moved
- 🎵 Formats: **MP3, M4A, FLAC, OGG, Opus** (plus AAC, ALAC, WAV, AIFF)
- ⌨️ Keyboard media keys, Control Center, shortcuts (Space, ⌘→ / ⌘←, ⌘P, ⌘N, ⌘L…)
- 🆓 **Free and open source** (MIT)

## 🔄 Frequent updates

BetterMusique is **actively developed and updated regularly**, with new features and fixes.

- 🔔 **Get notified of new versions**: at the top of this page, click **Watch → Custom → Releases → Apply**.
- 📝 See what changed in each version: [`CHANGELOG.md`](CHANGELOG.md).
- 💬 Ideas and feedback are very welcome in the [Issues](https://github.com/overclocker972/BetterMusique/issues)!

## 📦 Installation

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

### Step 5 — Download

Paste a link to a **song, album or playlist**. If a song can't be found, paste a YouTube/SoundCloud link yourself in the field provided and click **“Use this link”**, or enable SoundCloud in **Settings → Audio sources**.

### Step 6 — In BetterMusique

- On first launch, choose **`~/Documents/Musique`** (Documents ▸ Musique).
- Songs appear **automatically in Général** as soon as they're downloaded.
- Downtify playlists (`.m3u` files) are **imported automatically** as BetterMusique playlists (the `.m3u` files themselves are never modified).

> ⚖️ Everyone is responsible for respecting copyright and the laws of their country regarding downloading content.

## 🛠️ Build from source

Requirements: macOS 26+, and **Xcode 26** or the **Command Line Tools** with the macOS 26 SDK (`xcode-select --install`).

```bash
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique

./scripts/test.sh        # unit tests (data in a temporary folder)
./scripts/make-dmg.sh    # universal app (arm64 + x86_64) + build/BetterMusique-<version>.dmg
open build/BetterMusique.app
```

Other scripts:

| Script | What it does |
|---|---|
| `scripts/build.sh` | tests → Release build → **installs into /Applications** (`--no-install` to only build, `--no-tests` to skip tests) |
| `scripts/dev-build.sh` | quick `swift build` (debug or release) |
| `scripts/make-dmg.sh [version]` | universal app, ad-hoc signature, drag-to-Applications `.dmg` and its SHA-256 |
| `scripts/make-demo-library.swift <folder>` | generates a royalty-free demo library (fictional songs, artwork, lyrics, playlists) |

**Try it without touching your own data:** two environment variables isolate the app completely.

```bash
swift scripts/make-demo-library.swift /tmp/bm-demo
BM_MUSIC_DIR=/tmp/bm-demo BM_SUPPORT_DIR=$(mktemp -d) build/BetterMusique.app/Contents/MacOS/BetterMusique
```

- `BM_MUSIC_DIR` — music folder to use (never remembered).
- `BM_SUPPORT_DIR` — where playlists, cache and backups go (normally `~/Library/Application Support/BetterMusique/`).

**Project layout:** `Sources/BetterMusique/Models` (tracks, albums, playlists) · `Services` (scanner + FSEvents, cache, artwork, LRC lyrics, playlists + backups, Downtify import, player) · `Views` (SwiftUI interface) · `Tests/BetterMusiqueTests` (unit tests). `project.yml` can generate an Xcode project with [XcodeGen](https://github.com/yonaskolb/XcodeGen).

## 🤝 Contributing & reporting a bug

Contributions are welcome!

- 🐞 Found a bug? [Open an issue](https://github.com/overclocker972/BetterMusique/issues/new/choose) with the **Bug report** template.
- 💡 Have an idea? Use the **Idea** template.
- 🔧 Want to code? Fork the repo, create a branch, run `./scripts/test.sh`, then open a Pull Request.

## 📄 License

BetterMusique is released under the [MIT License](LICENSE) — free to use, modify and share.
