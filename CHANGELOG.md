# Changelog

All notable changes to BetterMusique are listed here. / Toutes les évolutions notables de BetterMusique sont listées ici.

The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [1.0.0] — 2026-11-30

First public release. / Première version publique.

### Added / Ajouté
- 📂 Reads a music folder directly (default `~/Documents/Musique`, chosen on first launch), including loose files in sub-folders.
- ⚡ Real-time folder watching (FSEvents): new files appear automatically, deleted files disappear, no manual import.
- 📥 **Général**: an inbox for every song that is not in a playlist yet; songs leave Général as soon as they are added to a playlist.
- 🏠 **Home** with large playlist cards and a shortcut to the songs to sort.
- 📚 Library by songs, albums and artists, plus instant search.
- 🎶 Playlists: create, rename, delete, add/remove (⌘P, right click, + button), undo (⌘Z); saved automatically with 3 rotating backups.
- 🔗 Automatic import of Downtify `.m3u` playlists (the `.m3u` files are never modified).
- 🖼️ Artwork from embedded tags (MP3, M4A, FLAC, Ogg, Opus) or `cover.jpg` / `folder.jpg`.
- 🎤 Synced lyrics from `.lrc` files or embedded lyrics.
- 🎨 Full-screen player with an animated gradient based on the album colours.
- 🫧 Native Liquid Glass design (macOS 26).
- ⌨️ Media keys, Control Center / Now Playing, keyboard shortcuts.
- 🔒 100 % local: no account, no network access, your music files are never modified or moved.
- 💻 Universal app (Apple Silicon + Intel).
