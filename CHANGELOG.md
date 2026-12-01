# Changelog

All notable changes to BetterMusique are listed here. / Toutes les évolutions notables de BetterMusique sont listées ici.

The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [1.1.0] — 2026-12-01

### Added / Ajouté
- ⚙️ **Settings window (⌘,)** in Liquid Glass with 7 tabs, every setting saved and applied instantly. / **Fenêtre Réglages (⌘,)** en Liquid Glass, 7 onglets, chaque réglage sauvegardé et appliqué immédiatement.
- 🫧 **Liquid Glass intensity** slider (Transparent → Opaque) for the whole app, live preview, “Default” button. / Curseur d'**intensité du Liquid Glass** pour toute l'app, aperçu en direct, bouton « Par défaut ».
- 🎚️ **10-band equalizer** (32 Hz–16 kHz, ±12 dB) + preamp, 16 presets, custom presets (create, rename, delete), quick access from the full-screen player (⌥⌘E). / **Égaliseur 10 bandes** + préampli, 16 préréglages, préréglages personnels, accès rapide depuis le lecteur.
- 🔊 New **AVAudioEngine** playback engine: gapless playback kept, **crossfade** (0–12 s), **volume normalization**, peak limiter. / Nouveau moteur audio : enchaînement sans blanc conservé, **fondu enchaîné**, **normalisation du volume**, limiteur.
- 🖼️ **4 full-screen player backgrounds**: animated gradient, **turntable**, Downtify **music video** (`<song>-video.mp4/.mov/.m4v`, muted and synced, with a fallback background), **animated artwork** (Ken Burns + breathing with the music). Lyrics can be hidden and resized. / **4 fonds du lecteur** : dégradé, **tourne-disque**, **clip vidéo** Downtify, **pochette animée** ; paroles masquables et redimensionnables.
- 🌙 **“BetterMusique” screen saver** (turntable, synced lyrics or animation; clock + last artwork when idle), installable from Settings. / **Économiseur d'écran** installable depuis les Réglages.
- 🔒 Complete **Now Playing** info for the lock screen and Control Center (1024 px artwork, album artist, track number, queue position, shuffle/repeat). / Infos **À l'écoute** complètes pour l'écran verrouillé.
- Light / Dark / Automatic theme, launch at login, restore the queue at launch (optional), Downtify import toggle, ⌘F to search, playlists in search results. / Thème, ouverture à la connexion, reprise de la file, import Downtify désactivable, ⌘F, playlists dans la recherche.

### Fixed / Corrigé
- Full-screen player: the page title, search field and sidebar button stayed visible and clickable on top of the player. / Titre, recherche et bouton de barre latérale restaient actifs par-dessus le lecteur plein écran.
- Search did not find playlists. / La recherche ne trouvait pas les playlists.
- A file added right when the app started (before folder watching was running) never appeared. / Un fichier ajouté au lancement n'apparaissait jamais.
- An `.lrc` file added while an accented song was playing was ignored. / Un `.lrc` ajouté pendant un titre accentué était ignoré.
- If the playing file disappeared, the whole queue was lost (playback now moves on to the next song). / Si le fichier en cours disparaissait, toute la file était perdue.
- The `-musicRoot` / `BM_MUSIC_DIR` test folder could overwrite the saved music folder. / Le dossier de test pouvait remplacer le dossier musique enregistré.
- Progress bar times did not follow while dragging. / Les temps ne suivaient pas pendant le glissement.
- “Play next” on missing songs showed “0 songs”. / « Lire ensuite » sur des morceaux introuvables affichait « 0 morceaux ».
- Control Center position was not updated after restoring playback at launch. / Position non mise à jour dans le Centre de contrôle après la reprise.
- Memory leak: media key handlers kept the player alive. / Fuite mémoire : les commandes multimédia gardaient le lecteur en vie.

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
